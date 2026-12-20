using System.Globalization;
using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// The budget check of an event. The Phase 08 rule engine decides compliance; this service shows its results with a plain-language
/// explanation (a template, or the validated AI text when it is fresh), the closed list of candidate fixes with effects computed on
/// a copy, and an order for them. It always answers without AI. "Apply fix" is the organizer's own action and goes through the
/// existing budget service with its validation, so a failure leaves nothing half done. Nothing here edits a rule, waives one,
/// changes the limit or lowers an approval requirement.
/// </summary>
public sealed class BudgetAdviceService(
    EventFlowDbContext db, EventAccess access, BudgetService budgets, ApprovalService approvals, AiRunQueue runs, AuditWriter audit,
    IOptions<AiServiceOptions> options, TimeProvider timeProvider)
{
    public static readonly IReadOnlySet<EventStatus> RunnableStatuses = new HashSet<EventStatus> { EventStatus.Draft, EventStatus.ChangesRequested };

    // ---- Reading ---------------------------------------------------------------------------------------------------

    public async Task<BudgetCheckResponse> GetAsync(Guid eventId, bool rulesOnly, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(eventId, ct);
        var state = await StateAsync(ev, ct);
        var latest = await LatestRunAsync(eventId, ct);
        var ai = await AiStateAsync(latest, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        BudgetAdviceSection? advice = null;
        var stale = false;
        if (!rulesOnly && ai.State == "ready" && ai.ProposalId is { } proposalId &&
            await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == proposalId, ct) is { } row)
        {
            var section = StoredProposal.ToContract(row).BudgetAdvice;
            if (section is not null && section.Fingerprint == state.Fingerprint)
            {
                advice = section;
            }
            else if (section is not null)
            {
                stale = true;
                ai = new AiAssistState("stale", ai.RunId, ai.ProposalId, "The budget changed after the AI advice was written. Run the check again.");
            }
        }

        return Compose(eventId, state, advice, ai, stale, now);
    }

    private sealed record CheckState(
        EventBudget Budget, IReadOnlyList<BudgetFixLine> Lines, IReadOnlyList<BudgetRule> Rules, BudgetEvaluation Evaluation,
        IReadOnlyList<BudgetFix> Fixes, string Fingerprint, BudgetApprovalOutlook Approval, BudgetContext Context, string Currency);

    /// <summary>The fingerprint of the budget as it is stored right now (limit, live lines, rule results).</summary>
    private async Task<string> CurrentFingerprintAsync(Guid eventId, CancellationToken ct)
    {
        var budget = await db.EventBudgets.AsNoTracking().FirstAsync(b => b.EventId == eventId, ct);
        var lines = await db.BudgetItems.AsNoTracking().Where(i => i.BudgetId == budget.Id && i.RemovedAt == null)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new BudgetFixLine(i.Id, i.Category, i.Description, i.Quantity, i.UnitCost, i.Amount, i.Source, i.SourceRef)).ToListAsync(ct);
        var rules = await db.BudgetRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Code).ToListAsync(ct);
        return BudgetAdvice.Fingerprint(budget.TotalLimit, lines, BudgetFixes.Evaluate(rules, budget.TotalLimit, lines).Results);
    }

    private async Task<CheckState> StateAsync(Event ev, CancellationToken ct)
    {
        var budget = await db.EventBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.EventId == ev.Id, ct)
                     ?? throw ProblemException.Conflict(ProblemTypes.InvalidState, "The event has no budget yet. Create one in the Budget tab first.");
        var lines = await db.BudgetItems.AsNoTracking().Where(i => i.BudgetId == budget.Id && i.RemovedAt == null)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new BudgetFixLine(i.Id, i.Category, i.Description, i.Quantity, i.UnitCost, i.Amount, i.Source, i.SourceRef)).ToListAsync(ct);
        var rules = await db.BudgetRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Code).ToListAsync(ct);
        var evaluation = BudgetFixes.Evaluate(rules, budget.TotalLimit, lines);
        var settings = options.Value;
        var fixes = BudgetFixes.Generate(rules, budget.TotalLimit, lines, settings.BudgetFixReducePercent, settings.MaxBudgetFixes);
        var fingerprint = BudgetAdvice.Fingerprint(budget.TotalLimit, lines, evaluation.Results);

        var engineLines = lines.Select(l => new BudgetLine(l.Id, l.Category, l.Description, l.Amount)).ToList();
        var policy = await approvals.MatchingPolicyAsync(ev, budget, engineLines, ct);
        var roleName = policy is null ? null : await db.Roles.AsNoTracking().Where(r => r.Id == policy.RequiredRoleId).Select(r => r.Name).FirstOrDefaultAsync(ct);
        var outlook = policy is null
            ? new BudgetApprovalOutlook(false, null, 0, null, "No active approval policy matches this budget yet; submission needs one.")
            : new BudgetApprovalOutlook(true, policy.Name, policy.MinApprovals, roleName,
                $"Policy “{policy.Name}” applies: {policy.MinApprovals.ToString(CultureInfo.InvariantCulture)} approval(s) from {roleName ?? "the required role"} would be needed.");

        var suggestions = await budgets.SuggestionsAsync(ev.Id, ct);
        decimal Sum(string prefix) => suggestions.Items.Where(s => s.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Sum(s => Money.TryParse(s.Amount, out var v) ? v : 0m);
        var venue = Sum("reservation:");
        var equipment = Sum("allocation:");
        var plan = await PlanTotalAsync(ev.Id, ct);
        var context = new BudgetContext(plan, venue > 0 ? Money.Format(venue) : null, equipment > 0 ? Money.Format(equipment) : null, lines.Count);
        return new CheckState(budget, lines, rules, evaluation, fixes, fingerprint, outlook, context, budget.Currency);
    }

    private async Task<string?> PlanTotalAsync(Guid eventId, CancellationToken ct)
    {
        var alive = new[] { AiProposalStatus.Validated, AiProposalStatus.Approved };
        var payloads = await db.AiProposals.AsNoTracking().Where(p => p.EventId == eventId && alive.Contains(p.Status))
            .OrderByDescending(p => p.Version).Take(8).Select(p => p.Payload).ToListAsync();
        foreach (var payload in payloads)
        {
            var stored = JsonSerializer.Deserialize<StoredProposal>(payload, StoredProposal.Json);
            if (stored?.Plan is not null && Money.TryParse(stored.CostEstimate.Total, out var total) && total > 0)
            {
                return Money.Format(total);
            }
        }

        return null;
    }

    private static BudgetCheckResponse Compose(Guid eventId, CheckState s, BudgetAdviceSection? advice, AiAssistState ai, bool stale, DateTime now)
    {
        var results = s.Evaluation.Results;
        var rules = results.Select(r =>
        {
            var aiText = advice?.Explanations.FirstOrDefault(e => e.RuleCode == r.RuleCode)?.Text;
            return new BudgetRuleView(r.RuleCode, r.RuleName, r.RuleType, r.Severity, r.Passed, r.Message, r.Details,
                aiText ?? BudgetAdvice.Explain(r), aiText is null ? BudgetExplanationSources.Template : BudgetExplanationSources.Ai);
        }).ToList();

        var recommended = advice?.Recommendations ?? [];
        var byId = s.Fixes.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var ordered = new List<BudgetFixView>();
        var rank = 0;
        foreach (var rec in recommended.Where(r => byId.ContainsKey(r.FixId)))
        {
            ordered.Add(new BudgetFixView(byId[rec.FixId], ++rank, true, rec.Reason, rec.TradeOff ?? BudgetAdvice.TradeOff(byId[rec.FixId]), "ai"));
        }

        foreach (var fix in s.Fixes.Where(f => ordered.All(o => o.Fix.Id != f.Id)))
        {
            ordered.Add(new BudgetFixView(fix, ++rank, advice is null && rank <= 3 && fix.Effect.FailingAfter < fix.Effect.FailingBefore,
                BudgetAdvice.Reason(fix), BudgetAdvice.TradeOff(fix), "rules"));
        }

        var risks = advice?.Risks is { Count: > 0 } aiRisks ? aiRisks : TemplateRisks(s);
        var blocking = s.Evaluation.HasBlockingFailures;
        return new BudgetCheckResponse(eventId, advice is null ? ShortlistProvenance.RuleBased : ShortlistProvenance.AiAssisted, s.Currency,
            Money.Format(s.Lines.Sum(l => l.Amount)), Money.Format(s.Budget.TotalLimit), blocking, s.Evaluation.Warnings.Count(), rules, ordered,
            risks, advice?.Note, s.Approval, s.Context, ai, stale, s.Fingerprint, now, BudgetAdvice.Authority);
    }

    private static IReadOnlyList<string> TemplateRisks(CheckState s)
    {
        var risks = new List<string>();
        if (s.Evaluation.HasBlockingFailures)
        {
            risks.Add("A blocking rule fails, so the event cannot be submitted for approval until it is fixed.");
        }
        else if (s.Evaluation.Warnings.Any())
        {
            risks.Add("Warnings do not block submission, but approvers will see them.");
        }

        if (s.Approval.PolicyFound && s.Approval.MinApprovals > 1)
        {
            risks.Add($"This budget needs {s.Approval.MinApprovals.ToString(CultureInfo.InvariantCulture)} approvals, so review will take longer.");
        }

        if (!s.Approval.PolicyFound)
        {
            risks.Add("No approval policy matches this budget; an administrator must add one before it can be submitted.");
        }

        return risks;
    }

    // ---- The AI run -------------------------------------------------------------------------------------------------

    /// <summary>Starts an AI run that explains and orders the fixes. Own events only; one active budget run per event.</summary>
    public async Task<BudgetRunResult> QueueRunAsync(Guid eventId, CancellationToken ct)
    {
        if (!runs.IsEnabled)
        {
            throw new ProblemException(501, ProblemTypes.AiNotEnabled, "The AI service is not configured.");
        }

        var ev = await access.LoadAsync(eventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        if (!RunnableStatuses.Contains(ev.Status))
        {
            throw ProblemException.Conflict(ProblemTypes.InvalidState,
                $"The budget can be checked while the event is Draft or ChangesRequested; it is {ev.Status}.",
                new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
        }

        var state = await StateAsync(ev, ct);
        var failing = state.Evaluation.Results.Count(r => !r.Passed);
        if (failing == 0)
        {
            throw ProblemException.Conflict(ProblemTypes.NoCandidates, "Every budget rule passes, so there is nothing for the AI to explain.");
        }

        var facts = Facts(ev, state);
        var run = await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            if (await db.AiWorkflows.AnyAsync(w => w.EventId == eventId && w.Kind == AiWorkflowKinds.BudgetCheck &&
                    (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running), c))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    "A budget check for this event is still in progress. Wait for it to finish, or cancel it.");
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var request = await db.EventRequests.Where(r => r.EventId == eventId).OrderByDescending(r => r.Version).FirstOrDefaultAsync(c);
            if (request is null)
            {
                request = new EventRequest
                {
                    EventId = eventId, Version = 1, Objectives = "Check the budget of this event.",
                    Requirements = """{"format":"InPerson","requiredVenueFeatures":[],"equipmentWishes":[]}""",
                    ExpectedAttendance = ev.ExpectedAttendance, SubmittedBy = access.UserId, SubmittedAt = now,
                };
                db.EventRequests.Add(request);
                await db.SaveChangesAsync(c);
            }

            var workflow = await runs.QueueAsync(eventId, request.Id, access.UserId, c, cancelActive: false, kind: AiWorkflowKinds.BudgetCheck);
            db.AiWorkflowSteps.Add(new AiWorkflowStep
            {
                WorkflowId = workflow.Id, StepKey = BudgetRuns.StepKey, Agent = BudgetRuns.StepAgent,
                Status = AiStepStatus.Pending, Summary = BudgetRuns.Serialize(facts),
            });
            audit.Add(AiAuditActions.BudgetRunQueued, AiAuditActions.RunEntity, workflow.Id.ToString(), access.UserId,
                new { eventId, failingRules = failing, fixes = state.Fixes.Count });
            await db.SaveChangesAsync(c);
            return workflow;
        }, ct);
        return new BudgetRunResult(run.Id, state.Fixes.Count, failing);
    }

    private static BudgetRunFacts Facts(Event ev, CheckState s)
    {
        var input = new AiBudgetRunInput(
            new AiBudgetEvent(AiText.ForModel(ev.Title, 200) ?? "Event", AiText.ForModel(ev.Description, 600), ev.ExpectedAttendance, s.Currency),
            Money.Format(s.Lines.Sum(l => l.Amount)), Money.Format(s.Budget.TotalLimit),
            [.. s.Lines.Select(l => new AiBudgetLine(l.Id, l.Category.ToString(), AiText.ForModel(l.Description, 120) ?? "",
                l.Quantity.ToString("0.##", CultureInfo.InvariantCulture), Money.Format(l.UnitCost), Money.Format(l.Amount)))],
            [.. s.Evaluation.Results.Select(r => new AiBudgetRule(r.RuleCode, r.RuleName, r.RuleType.ToString(), r.Severity.ToString(), r.Passed, r.Message, r.Details))],
            [.. s.Fixes.Select(f => new AiBudgetFix(f.Id, f.Kind, f.Title, f.Category.ToString(), f.NewQuantity, f.NewAmount, f.Effect))],
            s.Context, s.Approval);
        return new BudgetRunFacts(input, s.Fingerprint);
    }

    // ---- Apply a fix (the organizer's own, audited action) -----------------------------------------------------------

    /// <summary>
    /// Applies one candidate fix through <see cref="BudgetService"/>. The fix must still be in the candidate list computed now,
    /// and the check the organizer saw must still be current (409 <c>stale-fix</c> otherwise). The change is one budget service
    /// call (its own transaction and validation); an audit row records who applied it and who recommended it.
    /// </summary>
    public async Task<BudgetFixApplyResponse> ApplyFixAsync(Guid eventId, BudgetFixApplyRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ev = await access.LoadAsync(eventId, Permissions.Budgets.ManageOwn, null, track: false, ct);
        var before = await StateAsync(ev, ct);
        if (request.Fingerprint is { Length: > 0 } seen && seen != before.Fingerprint)
        {
            throw Stale();
        }

        var fix = before.Fixes.FirstOrDefault(f => string.Equals(f.Id, request.FixId, StringComparison.Ordinal)) ?? throw Stale();
        var recommendedBy = (await GetAsync(eventId, false, ct)).Fixes.FirstOrDefault(f => f.Fix.Id == fix.Id)?.RecommendedBy ?? "rules";
        var quantity = decimal.Parse(fix.NewQuantity, NumberStyles.Number, CultureInfo.InvariantCulture);
        var unit = decimal.Parse(fix.UnitCost, NumberStyles.Number, CultureInfo.InvariantCulture);
        async Task InTransaction(CancellationToken c)
        {
            // The budget row is locked here. A second apply of the same fix, or any other edit that got in first, changed the
            // fingerprint: refuse instead of applying the fix to a budget it was not computed for.
            if (await CurrentFingerprintAsync(eventId, c) != before.Fingerprint)
            {
                throw Stale();
            }

            WriteProvenance();
        }

        void WriteProvenance() => audit.Add(AiAuditActions.BudgetFixApplied, AiAuditActions.RunEntity, eventId.ToString(), access.UserId, new
        {
            eventId, fixId = fix.Id, fix.Kind, itemId = fix.ItemId, recommendedBy, totalBefore = fix.Effect.TotalBefore, totalAfter = fix.Effect.TotalAfter,
            failingBefore = fix.Effect.FailingBefore, failingAfter = fix.Effect.FailingAfter,
        });

        try
        {
            // The provenance row is added inside the budget change's own transaction: both commit or neither does.
            if (fix.ItemId is { } itemId)
            {
                var version = await db.BudgetItems.AsNoTracking().Where(i => i.Id == itemId).Select(i => i.RowVersion).FirstAsync(ct);
                await budgets.UpdateItemAsync(eventId, itemId, new BudgetItemCommand(fix.Category, fix.Description, quantity, unit), version, ct, InTransaction);
            }
            else
            {
                await budgets.AddItemAsync(eventId, new BudgetItemCommand(fix.Category, fix.Description, quantity, unit), ct, InTransaction);
            }
        }
        catch (ProblemException ex) when (ex.Status == 412)
        {
            throw Stale();
        }

        return new BudgetFixApplyResponse(eventId, fix.Id, fix.Kind, fix.ItemId, "applied", await GetAsync(eventId, false, ct));
    }

    private static ProblemException Stale() => ProblemException.Conflict(ProblemTypes.StaleFix,
        "The budget changed, so this fix no longer applies as shown. Check the budget again.");

    // ---- AI state ----------------------------------------------------------------------------------------------------

    private async Task<AiWorkflow?> LatestRunAsync(Guid eventId, CancellationToken ct) =>
        await db.AiWorkflows.AsNoTracking().Where(w => w.EventId == eventId && w.Kind == AiWorkflowKinds.BudgetCheck)
            .OrderByDescending(w => w.CreatedAt).FirstOrDefaultAsync(ct);

    private async Task<AiAssistState> AiStateAsync(AiWorkflow? run, CancellationToken ct) =>
        await AiRunStates.ForAsync(db, runs.IsEnabled, run, ct);
}
