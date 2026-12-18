using System.Text.Json;
using System.Text.RegularExpressions;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// What the AI service may write: the progress of its current dispatch and a proposal. The payload is untrusted: it is
/// bounded and checked against the database before anything is stored, and nothing in it books anything.
/// </summary>
public sealed partial class AiCallbackService(
    EventFlowDbContext db, AuditWriter audit, PlatformSettings platform, TimeProvider timeProvider,
    Microsoft.Extensions.Options.IOptions<AiServiceOptions> options, VenueCandidateService candidates,
    ResourceCandidateService resources)
{
    private const int MaxText = 500;

    public async Task<AiProgressResponse> ProgressAsync(Guid runId, AiProgressInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Step is null || !StepKey().IsMatch(input.Step) || input.Step == AiRunKinds.VenueStepKey || input.Step == ResourceRuns.StepKey || input.Step == BudgetRuns.StepKey || input.Percent is < 0 or > 100 ||
            input.Model is { Length: > 100 } || input.TokensUsed is < 0)
        {
            throw ProblemException.Validation("step", "A step is a short lower_snake_case key and percent is 0 to 100.");
        }

        return await WithRunAsync(runId, input.DispatchId, async (run, now) =>
        {
            run.ReportProgress(input.Step, input.Percent, now);
            run.Model = input.Model ?? run.Model;
            run.TokensUsed = input.TokensUsed ?? run.TokensUsed;

            var step = await db.AiWorkflowSteps.FirstOrDefaultAsync(s => s.WorkflowId == run.Id && s.StepKey == input.Step, ct);
            if (step is null)
            {
                step = new AiWorkflowStep { WorkflowId = run.Id, StepKey = input.Step, Agent = input.Step };
                db.AiWorkflowSteps.Add(step);
            }

            step.Status = input.State;
            step.StartedAt ??= now;
            step.FinishedAt = input.State is AiStepStatus.Running or AiStepStatus.Pending ? null : now;
            step.Error = input.Error is null ? null : AiErrors.Sanitize(input.Error);

            if (input.FailRun)
            {
                run.Fail(AiErrors.Sanitize(input.Error ?? "The AI service could not complete the run."), now);
                audit.Add(AiAuditActions.RunFailed, AiAuditActions.RunEntity, run.Id.ToString(), null,
                    new { run.EventId, step = input.Step });
                Outbox.Add(db, OutboxTypes.AiRunFailed, new { eventId = run.EventId, runId = run.Id, kind = run.Kind }, now);
            }

            return new AiProgressResponse(run.Id, run.Status);
        }, ct);
    }

    public async Task<ProposalSubmissionResponse> SubmitAsync(ProposalSubmissionInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        await ValidateAsync(input, ct);

        // A repeated submission of the same dispatch (a retried call) gets the stored proposal back.
        var head = await db.AiWorkflows.AsNoTracking().Where(w => w.Id == input.RunId)
                       .Select(w => new { w.DispatchId }).FirstOrDefaultAsync(ct)
                   ?? throw ProblemException.NotFound("The AI run does not exist.");
        if (head.DispatchId == input.DispatchId && await ExistingAsync(input.RunId, ct) is { } existing)
        {
            return existing;
        }

        return await WithRunAsync(input.RunId, input.DispatchId, async (run, now) =>
        {
            var isVenue = run.Kind == AiWorkflowKinds.VenueSearch;
            var isResource = run.Kind == AiWorkflowKinds.ResourceSearch;
            var snapshot = isVenue ? await VenueRuns.SnapshotAsync(db, run.Id, ct) : null;
            var isBudget = run.Kind == AiWorkflowKinds.BudgetCheck;
            var resourceSnapshot = isResource ? await ResourceRuns.SnapshotAsync(db, run.Id, ct) : null;
            var budgetSnapshot = isBudget ? await BudgetRuns.SnapshotAsync(db, run.Id, ct) : null;
            if (!isBudget && input.BudgetAdvice is not null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "Budget advice belongs to a budget run.");
            }

            if (isBudget && (input.Plan is not null || input.VenueShortlist is not null || input.ResourceProposal is not null))
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "A budget run does not propose a plan, a shortlist or an equipment list.");
            }

            if (isBudget && budgetSnapshot is null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "The budget run has no stored rule and fix list.");
            }

            if (!isVenue && input.VenueShortlist is not null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "A venue shortlist belongs to a venue run.");
            }

            if (!isResource && input.ResourceProposal is not null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "An equipment proposal belongs to an equipment run.");
            }

            if ((isVenue || isResource) && input.Plan is not null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "A venue or equipment run does not propose a plan.");
            }

            if (isResource && resourceSnapshot is null)
            {
                throw new ProblemException(422, ProblemTypes.InvalidProposal, "The equipment run has no stored candidate list.");
            }

            var version = (await db.AiProposals.Where(p => p.EventId == run.EventId).MaxAsync(p => (int?)p.Version, ct) ?? 0) + 1;
            AiProposalStatus[] replaceable = [AiProposalStatus.Draft, AiProposalStatus.Validated, AiProposalStatus.Invalid];
            // A new proposal replaces older ones of its own kind only: a venue shortlist never supersedes a plan.
            var older = await db.AiProposals.Where(p => p.EventId == run.EventId && replaceable.Contains(p.Status)).ToListAsync(ct);
            var kinds = await VenueRuns.KindsAsync(db, [.. older.Select(p => p.WorkflowId).Distinct()], ct);
            foreach (var superseded in older.Where(o => kinds.GetValueOrDefault(o.WorkflowId) == run.Kind))
            {
                superseded.Status = AiProposalStatus.Superseded;
            }

            IReadOnlyList<ProposalValidationResult> results;
            string payload;
            IEnumerable<AiProposalItem> items;
            var proposalId = Guid.CreateVersion7();
            if (!isVenue && !isResource && !isBudget)
            {
                var ev = await db.Events.AsNoTracking().FirstAsync(e => e.Id == run.EventId, ct);
                var request = await db.EventRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == run.EventRequestId, ct);
                var facts = new ProposalFacts(ev.StartsAt, ev.EndsAt, request?.ExpectedAttendance ?? input.Requirements.ExpectedAttendance,
                    request?.BudgetLimit, await platform.DefaultCurrencyAsync(ct), options.Value.BudgetTolerancePercent);
                results = ProposalValidator.Validate(input, facts);
                payload = JsonSerializer.Serialize(new StoredProposal(input.Requirements, input.VenueOptions, input.ResourcePlan,
                    input.CostEstimate, input.Risks, input.RequiredApprovals, input.ComplianceFlags, input.Plan), StoredProposal.Json);
                items = Items(proposalId, input);
            }
            else if (isBudget)
            {
                var outcome = BudgetAdvice.Evaluate(input, budgetSnapshot!.Facts);
                results = outcome.Results;
                payload = JsonSerializer.Serialize(new StoredProposal(input.Requirements, [], [], input.CostEstimate, input.Risks, [], [],
                    null, null, null, outcome.Section), StoredProposal.Json);
                items = [];
            }
            else if (isResource)
            {
                var facts = resourceSnapshot!.Facts;
                var window = facts.Input.Window;
                var ids = facts.Input.Needs.SelectMany(n => n.Candidates.Select(c => c.EquipmentId)).Distinct().ToList();
                var live = await resources.LiveAsync(run.EventId, ids, window.From, window.To, ct);
                var zone = await db.Events.AsNoTracking().Where(e => e.Id == run.EventId).Select(e => e.TimeZone).FirstAsync(ct);
                var outcome = ResourceProposals.Evaluate(input, facts, live, ResourceCandidateService.Pricing(zone, window.From, window.To),
                    options.Value.MaxResourceItemsPerLine, options.Value.MaxResourceQuantity);
                results = outcome.Results;
                payload = JsonSerializer.Serialize(new StoredProposal(input.Requirements, [], [], input.CostEstimate, input.Risks, [], [],
                    null, null, outcome.Section), StoredProposal.Json);
                var rank = 0;
                items = outcome.Section.Lines.SelectMany(l => l.Items).Select(i => new AiProposalItem
                {
                    ProposalId = proposalId, ItemType = ProposalItemType.Equipment, EquipmentId = i.EquipmentId, Quantity = i.Quantity,
                    StartsAt = window.From, EndsAt = window.To, Amount = Money.TryParse(i.LineCost, out var cost) ? cost : null, Rank = ++rank,
                });
            }
            else
            {
                var (live, free) = await candidates.LiveAsync([.. snapshot!.Entries.Select(e => e.VenueId)], snapshot.Input.Window.From,
                    snapshot.Input.Window.To, ct);
                var outcome = VenueProposals.Evaluate(input, snapshot.Entries, snapshot.Input.Window, snapshot.Input.Filters, live, free,
                    options.Value.MaxVenueCandidates);
                results = outcome.Results;
                payload = JsonSerializer.Serialize(new StoredProposal(input.Requirements, [], [], input.CostEstimate, input.Risks, [], [],
                    null, outcome.Section), StoredProposal.Json);
                items = outcome.Section.Entries.Select(e => new AiProposalItem
                {
                    ProposalId = proposalId, ItemType = ProposalItemType.Venue, VenueId = e.VenueId, StartsAt = outcome.Section.Window.From,
                    EndsAt = outcome.Section.Window.To, Amount = Money.TryParse(e.Price.Amount, out var price) ? price : null, Rank = e.Rank,
                });
            }

            var valid = ProposalValidator.IsValid(results);
            var proposal = new AiProposal
            {
                Id = proposalId,
                WorkflowId = run.Id,
                EventId = run.EventId,
                Version = version,
                SchemaVersion = input.SchemaVersion,
                Payload = payload,
                Status = valid ? AiProposalStatus.Validated : AiProposalStatus.Invalid,
            };
            db.AiProposals.Add(proposal);
            db.AiProposalItems.AddRange(items);
            db.AiValidationResults.AddRange(results.Select(r => new AiValidationResult
            {
                ProposalId = proposal.Id, RuleCode = r.RuleCode, Severity = r.Severity, Passed = r.Passed, Message = r.Message,
            }));
            run.AwaitReview(now);
            Outbox.Add(db, valid ? (isVenue ? OutboxTypes.AiVenueShortlistReady : isResource ? OutboxTypes.AiResourceProposalReady : isBudget ? OutboxTypes.AiBudgetAdviceReady : OutboxTypes.AiProposalReady)
                : OutboxTypes.AiProposalInvalid,
                new { eventId = run.EventId, runId = run.Id, proposalId = proposal.Id, kind = run.Kind }, now);
            audit.Add(AiAuditActions.ProposalSubmitted, AiAuditActions.RunEntity, run.Id.ToString(), null,
                new { run.EventId, proposalId = proposal.Id, version, valid, kind = run.Kind,
                    failed = results.Where(r => !r.Passed && r.Severity == ValidationSeverity.Blocking).Select(r => r.RuleCode) });
            return new ProposalSubmissionResponse(proposal.Id, version, run.Id, run.Status, proposal.Status);
        }, ct);
    }

    private async Task<ProposalSubmissionResponse?> ExistingAsync(Guid runId, CancellationToken ct)
    {
        var found = await db.AiProposals.AsNoTracking().Where(p => p.WorkflowId == runId)
            .OrderByDescending(p => p.Version).Select(p => new { p.Id, p.Version, p.Status }).FirstOrDefaultAsync(ct);
        return found is null
            ? null
            : new ProposalSubmissionResponse(found.Id, found.Version, runId, AiWorkflowStatus.AwaitingReview, found.Status);
    }

    /// <summary>Runs a change under the event and run locks, only for the current dispatch of an active run.</summary>
    private async Task<T> WithRunAsync<T>(Guid runId, Guid dispatchId, Func<AiWorkflow, DateTime, Task<T>> change, CancellationToken ct)
    {
        var eventId = await db.AiWorkflows.AsNoTracking().Where(w => w.Id == runId).Select(w => (Guid?)w.EventId)
                          .FirstOrDefaultAsync(ct)
                      ?? throw ProblemException.NotFound("The AI run does not exist.");
        return await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            var run = await AiRunRows.LockAsync(db, runId, c) ?? throw ProblemException.NotFound("The AI run does not exist.");
            if (!run.IsActive || run.DispatchId != dispatchId)
            {
                throw ProblemException.Conflict(ProblemTypes.RunNotActive,
                    "The run is no longer active for this dispatch: stop working on it.",
                    new Dictionary<string, object?> { ["runStatus"] = run.Status.ToString() });
            }

            var result = await change(run, timeProvider.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(c);
            return result;
        }, ct);
    }

    /// <summary>Schema 1.0: version, bounds, money, windows, ranks, and ids that exist.</summary>
    private async Task ValidateAsync(ProposalSubmissionInput p, CancellationToken ct)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Check(bool ok, string field, string message)
        {
            if (ok)
            {
                return;
            }

            if (!errors.TryGetValue(field, out var list))
            {
                errors[field] = list = [];
            }

            list.Add(message);
        }

        static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= MaxText;
        static bool Texts(IReadOnlyList<string>? values) => values is { Count: <= 20 } && values.All(Text);

        Check(p.SchemaVersion == ProposalV1.CurrentSchemaVersion, "schemaVersion",
            $"Only schema version {ProposalV1.CurrentSchemaVersion} is accepted.");
        Check(p.Requirements is { ExpectedAttendance: >= 0 } r && Text(r.Summary) && Texts(r.RequiredVenueFeatures), "requirements",
            "The requirements summary is missing or too long.");
        Check(p.VenueOptions is { Count: <= 10 } && p.VenueOptions.All(v => v is not null), "venueOptions", "At most 10 venue options.");
        Check(p.ResourcePlan is { Count: <= 50 } && p.ResourcePlan.All(l => l is not null), "resourcePlan", "At most 50 resource lines.");
        Check(p.CostEstimate is { Lines.Count: <= 50 }, "costEstimate", "A cost estimate with at most 50 lines is required.");
        Check(p.Risks is { Count: <= 20 } && p.Risks.All(x => x is not null && Text(x.Code) && Text(x.Message)), "risks",
            "At most 20 risks.");
        Check(p.RequiredApprovals is { Count: <= 10 } &&
              p.RequiredApprovals.All(x => x is not null && Text(x.Role) && Text(x.Reason) && x.MinApprovals is >= 1 and <= 20),
            "requiredApprovals", "At most 10 approvals, each for 1 to 20 people.");
        Check(p.ComplianceFlags is { Count: <= 20 } && p.ComplianceFlags.All(x => x is not null && Text(x.Code) && Text(x.Message)),
            "complianceFlags", "At most 20 compliance flags.");
        ThrowIfAny(errors);

        var currency = await platform.DefaultCurrencyAsync(ct);
        foreach (var v in p.VenueOptions)
        {
            Check(v.Rank is >= 1 and <= 100 && Window(v.Window) && Texts(v.FitReasons) && Texts(v.Conflicts), "venueOptions",
                "Each option needs a rank, a window and short reasons.");
            Check(v.Currency == currency && (v.PriceEstimate is null || Money.TryParse(v.PriceEstimate, out _)), "venueOptions",
                $"Prices are 2-decimal strings in {currency}.");
        }

        Check(p.VenueOptions.Select(v => v.Rank).Distinct().Count() == p.VenueOptions.Count, "venueOptions", "Ranks must be unique.");
        foreach (var line in p.ResourcePlan)
        {
            Check(line.Quantity is >= 1 and <= 100_000 && line.Shortage >= 0 && Window(line.Window) && line.Alternatives is { Count: <= 10 },
                "resourcePlan", "Each line needs a positive quantity and a window.");
        }

        Check(p.CostEstimate.Currency == currency, "costEstimate", $"The estimate must be in {currency}.");
        var total = 0m;
        foreach (var line in p.CostEstimate.Lines)
        {
            var amount = 0m;
            var ok = line is not null && Text(line.Description) && Enum.IsDefined(line.Category) && Money.TryParse(line.Amount, out amount);
            Check(ok, "costEstimate", "Each cost line needs a category, a description and a 2-decimal amount.");
            total += ok ? amount : 0m;
        }

        Check(Money.TryParse(p.CostEstimate.Total, out var stated) && stated == total, "costEstimate",
            "The total must equal the sum of the lines.");
        ThrowIfAny(errors);

        var venueIds = p.VenueOptions.Select(v => v.VenueId).Distinct().ToList();
        Check(await db.Venues.CountAsync(v => venueIds.Contains(v.Id) && v.IsActive, ct) == venueIds.Count,
            "venueOptions", "A venue does not exist or is inactive.");
        var equipmentIds = p.ResourcePlan.SelectMany(l => l.Alternatives.Append(l.EquipmentId)).Distinct().ToList();
        Check(await db.Equipment.CountAsync(e => equipmentIds.Contains(e.Id) && e.IsActive, ct) == equipmentIds.Count,
            "resourcePlan", "An equipment item does not exist or is inactive.");
        ThrowIfAny(errors);
    }

    private static bool Window(TimeWindowDto? w) =>
        w is not null && w.From.Kind == DateTimeKind.Utc && w.To.Kind == DateTimeKind.Utc && w.From < w.To;

    private static void ThrowIfAny(Dictionary<string, List<string>> errors)
    {
        if (errors.Count > 0)
        {
            throw new ProblemException(422, ProblemTypes.InvalidProposal, "The proposal was not accepted.",
                new Dictionary<string, object?> { ["errors"] = errors.ToDictionary(e => e.Key, e => e.Value.Distinct().ToArray()) });
        }
    }

    private static IEnumerable<AiProposalItem> Items(Guid proposalId, ProposalSubmissionInput p)
    {
        foreach (var v in p.VenueOptions)
        {
            yield return new AiProposalItem
            {
                ProposalId = proposalId, ItemType = ProposalItemType.Venue, VenueId = v.VenueId, StartsAt = v.Window.From,
                EndsAt = v.Window.To, Amount = Money.TryParse(v.PriceEstimate, out var price) ? price : null, Rank = v.Rank,
            };
        }

        var rank = 0;
        foreach (var line in p.ResourcePlan)
        {
            yield return new AiProposalItem
            {
                ProposalId = proposalId, ItemType = ProposalItemType.Equipment, EquipmentId = line.EquipmentId,
                Quantity = line.Quantity, StartsAt = line.Window.From, EndsAt = line.Window.To, Rank = ++rank,
            };
        }

        rank = 0;
        foreach (var line in p.CostEstimate.Lines)
        {
            _ = Money.TryParse(line.Amount, out var amount);
            yield return new AiProposalItem
            {
                ProposalId = proposalId, ItemType = ProposalItemType.Cost, Amount = amount, CostCategory = line.Category,
                Notes = line.Description, Rank = ++rank,
            };
        }
    }

    [GeneratedRegex("^[a-z][a-z_]{0,63}$")]
    private static partial Regex StepKey();
}

/// <summary>Error text from outside, made safe to store and show.</summary>
internal static partial class AiErrors
{
    public static string Sanitize(string error)
    {
        var text = Secretish().Replace(error, "[redacted]");
        return string.IsNullOrWhiteSpace(text) ? "Unknown error." : AiWorkflow.OneLine(text);
    }

    // Tokens, keys and e-mail addresses have no business in an error message.
    [GeneratedRegex(@"eyJ[\w-]+\.[\w-]+\.[\w-]+|AIza[\w-]{20,}|(?i:bearer)\s+\S+|[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.None, 100)]
    private static partial Regex Secretish();
}
