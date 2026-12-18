using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

internal static class ProposalReviews
{
    public static ProposalValidationResult ToResult(AiValidationResult r) => new(r.RuleCode, r.Severity, r.Passed, r.Message);
}

/// <summary>
/// What an organizer may do with a planning proposal: read it, accept it or reject it. Accepting applies only what the
/// system can apply deterministically through its own services (today: the budget outline, as budget lines of a Draft
/// budget); every other section stays on the proposal, read only. The event keeps its status, and nothing is booked,
/// reserved, published or sent for approval. A proposal is accepted at most once (an Approved proposal cannot be accepted
/// again), and the lines carry a source reference, so a repeated call can never add them twice.
/// </summary>
public sealed class ProposalReviewService(
    EventFlowDbContext db, EventAccess access, ICurrentUserAccessor currentUser, AuditWriter audit)
{
    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    private bool SeesAll =>
        currentUser.HasPermission(Permissions.Ai.Monitor) || currentUser.HasPermission(Permissions.Proposals.ReadAny);

    public async Task<ProposalV1> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await VisibleAsync(id, ct);
        return StoredProposal.ToContract(row, await ResultsAsync(id, ct));
    }

    public async Task<ProposalValidationResponse> ValidationAsync(Guid id, CancellationToken ct)
    {
        var row = await VisibleAsync(id, ct);
        var results = await db.AiValidationResults.AsNoTracking().Where(v => v.ProposalId == id).OrderBy(v => v.Id).ToListAsync(ct);
        var mapped = results.Select(ProposalReviews.ToResult).ToList();
        return new ProposalValidationResponse(id, row.Version, ProposalValidator.IsValid(mapped), mapped,
            results.Count > 0 ? results.Max(r => r.CreatedAt) : row.CreatedAt);
    }

    public async Task<ProposalReviewResult> AcceptAsync(Guid id, CancellationToken ct)
    {
        var (eventId, owned) = await OwnProposalAsync(id, ct);
        await RefuseVenueShortlistAsync(owned, ct);
        return await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await db.Events.AsNoTracking().FirstAsync(e => e.Id == eventId, c);
            if (!PlanningRequestService.PlannableStatuses.Contains(ev.Status))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    $"A proposal can be accepted while the event is Draft, ChangesRequested or PlanningFailed; this one is {ev.Status}.",
                    new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
            }

            await BudgetService.LockBudgetAsync(db, eventId, c);
            var row = (await db.AiProposals.FromSql($"SELECT p.*, p.xmin FROM ai_proposals p WHERE p.id = {id} FOR UPDATE").ToListAsync(c))
                .Single();
            if (row.Status != AiProposalStatus.Validated)
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    row.Status == AiProposalStatus.Invalid
                        ? "This proposal failed the checks and cannot be accepted."
                        : $"Only a validated, current proposal can be accepted; this one is {row.Status}.",
                    new Dictionary<string, object?> { ["proposalStatus"] = row.Status.ToString() });
            }

            var stored = System.Text.Json.JsonSerializer.Deserialize<StoredProposal>(row.Payload, StoredProposal.Json)!;
            var applied = new List<string>();
            var proposalOnly = new List<ProposalOnlySection>();
            const string NoTable = "There is nowhere to apply it yet: it stays on the proposal, to read.";
            if (stored.Plan is { } plan)
            {
                foreach (var section in new[] { "agenda", "tasks", "venueCriteria", "equipmentNeeds", "assumptions" })
                {
                    proposalOnly.Add(new ProposalOnlySection(section, NoTable));
                }

                var before = await ApplyBudgetAsync(ev.Id, row, plan.BudgetOutline, applied, proposalOnly, c);
                audit.Add(AiAuditActions.ProposalAccepted, AiAuditActions.ProposalEntity, row.Id.ToString(), UserId,
                    new { eventId, version = row.Version, before = new { status = "Validated", budgetLines = before.Lines, budgetPlanned = before.Total },
                        after = new { status = "Approved", budgetLines = before.Lines + before.Added, budgetPlanned = Money.Format(before.TotalAfter), applied,
                            proposalOnly = proposalOnly.Select(s => s.Section) } });
            }
            else
            {
                proposalOnly.Add(new ProposalOnlySection("plan", "The proposal has no planning section."));
                audit.Add(AiAuditActions.ProposalAccepted, AiAuditActions.ProposalEntity, row.Id.ToString(), UserId,
                    new { eventId, version = row.Version, before = new { status = "Validated" }, after = new { status = "Approved", applied } });
            }

            // "Approved" here means accepted by the organizer for the parts it applies. It is not the approval of the event.
            row.Status = AiProposalStatus.Approved;
            await db.SaveChangesAsync(c);
            return new ProposalReviewResult(StoredProposal.ToContract(row, await ResultsAsync(id, c)), applied, proposalOnly);
        }, ct);
    }

    public async Task<ProposalReviewResult> RejectAsync(Guid id, string reason, CancellationToken ct)
    {
        var text = reason?.Trim() ?? "";
        if (text.Length is 0 or > 500)
        {
            throw ProblemException.Validation("reason", "A reason of 1 to 500 characters is required.");
        }

        var (eventId, owned) = await OwnProposalAsync(id, ct);
        await RefuseVenueShortlistAsync(owned, ct);
        return await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            var row = (await db.AiProposals.FromSql($"SELECT p.*, p.xmin FROM ai_proposals p WHERE p.id = {id} FOR UPDATE").ToListAsync(c))
                .Single();
            if (row.Status != AiProposalStatus.Validated)
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    $"Only a validated, current proposal can be rejected; this one is {row.Status}.",
                    new Dictionary<string, object?> { ["proposalStatus"] = row.Status.ToString() });
            }

            row.Status = AiProposalStatus.Rejected;
            audit.Add(AiAuditActions.ProposalRejected, AiAuditActions.ProposalEntity, row.Id.ToString(), UserId,
                new { eventId, version = row.Version, before = new { status = "Validated" }, after = new { status = "Rejected" }, reason = text });
            await db.SaveChangesAsync(c);
            return new ProposalReviewResult(StoredProposal.ToContract(row, await ResultsAsync(id, c)), [], []);
        }, ct);
    }

    private sealed record BudgetBefore(int Lines, string Total, int Added, decimal TotalAfter);

    private async Task<BudgetBefore> ApplyBudgetAsync(
        Guid eventId, AiProposal proposal, PlanBudgetOutline outline, List<string> applied, List<ProposalOnlySection> proposalOnly,
        CancellationToken ct)
    {
        var budget = await db.EventBudgets.FirstOrDefaultAsync(b => b.EventId == eventId, ct);
        if (budget is null || budget.Status == BudgetStatus.Locked)
        {
            proposalOnly.Add(new ProposalOnlySection("budgetOutline", budget is null
                ? "The event has no budget yet. Create one and add these lines by hand."
                : "The budget is locked."));
            return new BudgetBefore(0, Money.Format(0m), 0, 0m);
        }

        var existing = await db.BudgetItems.Where(i => i.BudgetId == budget.Id && i.RemovedAt == null).ToListAsync(ct);
        if (!string.Equals(outline.Currency, budget.Currency, StringComparison.Ordinal))
        {
            proposalOnly.Add(new ProposalOnlySection("budgetOutline", $"The budget is in {budget.Currency}, the outline in {outline.Currency}."));
            return new BudgetBefore(existing.Count, Money.Format(existing.Sum(i => i.Amount)), 0, existing.Sum(i => i.Amount));
        }

        var planned = existing.Sum(i => i.Amount);
        var number = 0;
        foreach (var line in outline.Lines)
        {
            number++;
            _ = Money.TryParse(line.Amount, out var amount);
            var reference = $"ai:{proposal.Id:N}:{number}";
            if (existing.Any(i => i.SourceRef == reference))
            {
                continue;
            }

            // A budget line from the AI must point at the proposal row it came from (ck_budget_items_ai_source).
            var source = new AiProposalItem
            {
                ProposalId = proposal.Id, ItemType = ProposalItemType.Cost, Amount = amount, CostCategory = line.Category, Rank = number,
                Notes = line.Description.Trim(),
            };
            db.AiProposalItems.Add(source);
            var item = new BudgetItem
            {
                ProposalItemId = source.Id,
                BudgetId = budget.Id, Category = line.Category, Description = line.Description.Trim(), Quantity = 1m, UnitCost = amount,
                Amount = amount, Source = BudgetItemSource.AIProposal, SourceRef = reference,
            };
            db.BudgetItems.Add(item);
            audit.Add(BudgetAuditActions.ItemAdded, BudgetAuditActions.ItemEntity, item.Id.ToString(), UserId,
                new { eventId, budgetId = budget.Id, category = item.Category.ToString(), amount = Money.Format(amount), source = "AIProposal" });
        }

        applied.Add("budgetOutline");
        var added = number;
        var addedTotal = outline.Lines.Sum(l => Money.TryParse(l.Amount, out var a) ? a : 0m);
        return new BudgetBefore(existing.Count, Money.Format(planned), added, planned + addedTotal);
    }

    /// <summary>A venue shortlist is never accepted or rejected as a plan: the organizer places a hold from it, or dismisses it.</summary>
    private async Task RefuseVenueShortlistAsync(AiProposal row, CancellationToken ct)
    {
        if ((await VenueRuns.KindsAsync(db, [row.WorkflowId], ct)).GetValueOrDefault(row.WorkflowId) != AiWorkflowKinds.Planning)
        {
            throw ProblemException.Conflict(ProblemTypes.InvalidState,
                "Only a plan is accepted or rejected here. Act on a venue or equipment proposal from its own tab.");
        }
    }

    /// <summary>The proposal's event, if it is the caller's own and they may change it. Anything else looks missing.</summary>
    private async Task<(Guid EventId, AiProposal Row)> OwnProposalAsync(Guid id, CancellationToken ct)
    {
        var row = await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
                  ?? throw ProblemException.NotFound("The proposal does not exist.");
        // Own events only: there is no "any" form of accepting someone else's plan.
        await access.LoadAsync(row.EventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        if (!currentUser.HasPermission(Permissions.Events.UpdateOwn))
        {
            throw ProblemException.Forbidden("Changing your event needs the permission to update your own events.");
        }

        return (row.EventId, row);
    }

    private async Task<AiProposal> VisibleAsync(Guid id, CancellationToken ct)
    {
        var row = await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
                  ?? throw ProblemException.NotFound("The proposal does not exist.");
        if (SeesAll)
        {
            return row;
        }

        var own = await db.Events.AsNoTracking().AnyAsync(e => e.Id == row.EventId && e.OrganizerId == UserId, ct);
        return own && currentUser.HasPermission(Permissions.Proposals.ReadOwn)
            ? row
            : throw ProblemException.NotFound("The proposal does not exist.");
    }

    private async Task<IReadOnlyList<ProposalValidationResult>> ResultsAsync(Guid id, CancellationToken ct) =>
        [.. (await db.AiValidationResults.AsNoTracking().Where(v => v.ProposalId == id).OrderBy(v => v.Id).ToListAsync(ct))
            .Select(ProposalReviews.ToResult)];
}
