using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// The equipment list of an event. Always answers: the rule-based list is computed on the spot, and when a valid AI-assisted
/// result of the latest resource run exists it is returned instead (same shape, provenance <c>ai_assisted</c>), with
/// availability and costs read again now. When the AI run fails, is rejected or hits its quota, the rule-based list is
/// returned with the reason. Reading and asking never hold anything; only <see cref="AllocateAsync"/> does, line by line,
/// through the existing allocation service, for the organizer's own event.
/// </summary>
public sealed class ResourcePlanService(
    EventFlowDbContext db, EventAccess access, ResourceCandidateService candidates, AiRunQueue runs, AllocationService allocations,
    AuditWriter audit, IOptions<AiServiceOptions> options, TimeProvider timeProvider)
{
    public async Task<ResourceProposalResponse> GetAsync(Guid eventId, ResourceFilters? filters, bool rulesOnly, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(eventId, ct);
        var latest = await LatestRunAsync(eventId, ct);
        var ai = await AiStateAsync(latest, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (!rulesOnly && ai.State == "ready" && latest is not null &&
            await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == ai.ProposalId, ct) is { } row &&
            StoredProposal.ToContract(row).ResourceProposal is { } section)
        {
            var facts = latest.Facts;
            var ids = section.Lines.SelectMany(l => l.Items.Select(i => i.EquipmentId).Concat(l.Alternatives.Select(a => a.EquipmentId))).Distinct().ToList();
            var live = await candidates.LiveAsync(eventId, ids, section.Window.From, section.Window.To, ct);
            var price = ResourceCandidateService.Pricing(ev.TimeZone, section.Window.From, section.Window.To);
            var (lines, changed) = Refresh(section.Lines, live, price);
            var moved = ev.StartsAt is { } s && ev.EndsAt is { } e &&
                        (section.Window.From != s.AddMinutes(-section.Filters.SetupMinutes) || section.Window.To != e.AddMinutes(section.Filters.TeardownMinutes));
            return Response(eventId, ShortlistProvenance.AiAssisted, section.Window, facts.Currency, facts.Input.Event.ExpectedAttendance, lines,
                new ResourceExclusions(0, 0, 0, 0), section.Note, ai, section.Filters, moved || changed, now);
        }

        var search = await candidates.SearchAsync(ev, filters, ct);
        return Response(eventId, ShortlistProvenance.RuleBased, new TimeWindowDto(search.From, search.To), search.Currency, search.Attendees,
            search.Lines, search.Exclusions, null, ai, search.Filters, false, now);
    }

    /// <summary>Starts an AI run over the current need lines and catalog. Own events only; one active resource run per event.</summary>
    public async Task<ResourceRunResult> QueueRunAsync(Guid eventId, ResourceRunInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!runs.IsEnabled)
        {
            throw new ProblemException(501, ProblemTypes.AiNotEnabled, "The AI service is not configured.");
        }

        var ev = await access.LoadAsync(eventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        if (!ReservationService.ReservableStatuses.Contains(ev.Status))
        {
            throw ProblemException.Conflict(ProblemTypes.EventNotReservable,
                $"Equipment can be planned while the event is Draft, ChangesRequested, UnderReview or Approved; it is {ev.Status}.",
                new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
        }

        var filters = new ResourceFilters(input.Attendees, input.SetupMinutes, input.TeardownMinutes, input.Needs);
        var search = await candidates.SearchAsync(ev, filters, ct);
        if (search.Needs.Count == 0)
        {
            throw ProblemException.Conflict(ProblemTypes.NoCandidates,
                "There is nothing to plan: add the equipment you need, or accept a plan that lists it.");
        }

        if (search.CandidateCount == 0)
        {
            throw ProblemException.Conflict(ProblemTypes.NoCandidates,
                "No catalog item matches any need, so there is nothing for the AI to choose from.",
                new Dictionary<string, object?> { ["exclusions"] = search.Exclusions });
        }

        var run = await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            if (await db.AiWorkflows.AnyAsync(w => w.EventId == eventId && w.Kind == AiWorkflowKinds.ResourceSearch &&
                    (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running), c))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    "An equipment run for this event is still in progress. Wait for it to finish, or cancel it.");
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var request = await db.EventRequests.Where(r => r.EventId == eventId).OrderByDescending(r => r.Version).FirstOrDefaultAsync(c);
            if (request is null)
            {
                request = new EventRequest
                {
                    EventId = eventId, Version = 1, Objectives = "Plan the equipment for this event.",
                    Requirements = """{"format":"InPerson","requiredVenueFeatures":[],"equipmentWishes":[]}""",
                    ExpectedAttendance = search.Attendees, SubmittedBy = access.UserId, SubmittedAt = now,
                };
                db.EventRequests.Add(request);
                await db.SaveChangesAsync(c);
            }

            var workflow = await runs.QueueAsync(eventId, request.Id, access.UserId, c, cancelActive: false, kind: AiWorkflowKinds.ResourceSearch);
            var facts = new ResourceRunFacts(
                new AiResourceRunInput(new AiResourceEvent(search.Title, search.Description, search.Attendees, search.TimeZone, search.Currency),
                    new TimeWindowDto(search.From, search.To), search.ForModel),
                search.Needs, search.Filters, search.Currency);
            db.AiWorkflowSteps.Add(new AiWorkflowStep
            {
                WorkflowId = workflow.Id, StepKey = ResourceRuns.StepKey, Agent = ResourceRuns.StepAgent,
                Status = AiStepStatus.Pending, Summary = ResourceRuns.Serialize(facts),
            });
            audit.Add(AiAuditActions.ResourceRunQueued, AiAuditActions.RunEntity, workflow.Id.ToString(), access.UserId,
                new { eventId, needs = search.Needs.Count, candidates = search.CandidateCount });
            await db.SaveChangesAsync(c);
            return workflow;
        }, ct);
        return new ResourceRunResult(run.Id, search.Needs.Count, search.CandidateCount);
    }

    /// <summary>
    /// "Request allocation": each line is held on its own through <see cref="AllocationService"/> (event row, venue, equipment
    /// rows in ascending id order, all or nothing per line). A line that is short or refused changes nothing and does not
    /// affect the others. Nothing is held by viewing, by the AI, or without this call from the event's own organizer.
    /// </summary>
    public async Task<ResourceAllocationResponse> AllocateAsync(Guid eventId, ResourceAllocationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.Value;
        var ev = await access.ForUpdateAsync(eventId, ct);
        var lines = request.Lines ?? [];
        var errors = new Dictionary<string, string[]>();
        if (lines.Count is 0 || lines.Count > settings.MaxResourceNeeds || lines.Any(l => l is null || l.Items is null) ||
            lines.Select(l => l.NeedKey).Distinct(StringComparer.Ordinal).Count() != lines.Count)
        {
            errors["lines"] = [$"List 1 to {settings.MaxResourceNeeds} different need lines."];
        }
        else if (lines.Any(l => ResourceRules.Key(l.NeedKey ?? "") != l.NeedKey || string.IsNullOrEmpty(l.NeedKey) ||
                                l.Items.Count is 0 || l.Items.Count > settings.MaxResourceItemsPerLine ||
                                l.Items.Select(i => i.EquipmentId).Distinct().Count() != l.Items.Count ||
                                l.Items.Any(i => i.Quantity < 1 || i.Quantity > settings.MaxResourceQuantity)))
        {
            errors["lines"] = [$"Each line needs 1 to {settings.MaxResourceItemsPerLine} different items with a quantity from 1 to {settings.MaxResourceQuantity}."];
        }

        if (request.SetupMinutes is < 0 or > 24 * 60 || request.TeardownMinutes is < 0 or > 24 * 60)
        {
            errors["setupMinutes"] = ["Setup and teardown are 0 to 1440 minutes."];
        }

        if (errors.Count > 0)
        {
            throw ProblemException.Validation(errors);
        }

        if (ev.StartsAt is not { } start || ev.EndsAt is not { } end)
        {
            throw ProblemException.Conflict(ProblemTypes.InvalidState, "Set the event's start and end before requesting equipment.");
        }

        var from = start - TimeSpan.FromMinutes(request.SetupMinutes);
        var to = end + TimeSpan.FromMinutes(request.TeardownMinutes);
        var ids = lines.SelectMany(l => l.Items.Select(i => i.EquipmentId)).Distinct().ToList();
        var live = await candidates.LiveAsync(eventId, ids, from, to, ct);
        var outcomes = new List<ResourceLineOutcome>(lines.Count);
        foreach (var line in lines)
        {
            outcomes.Add(await HoldLineAsync(eventId, line, live, from, to, ct));
        }

        var held = outcomes.Count(o => o.Outcome == ResourceOutcomes.Held);
        audit.Add(AiAuditActions.ResourceAllocationRequested, AiAuditActions.RunEntity, eventId.ToString(), access.UserId,
            new { eventId, lines = lines.Count, held, notHeld = outcomes.Count - held });
        await db.SaveChangesAsync(ct);
        return new ResourceAllocationResponse(eventId, outcomes, held, outcomes.Count - held);
    }

    private async Task<ResourceLineOutcome> HoldLineAsync(
        Guid eventId, ResourceAllocationLine line, IReadOnlyDictionary<Guid, CatalogItem> live, DateTime from, DateTime to, CancellationToken ct)
    {
        var need = new ResourceNeed(line.NeedKey, line.NeedKey.Replace('-', ' '), null, ResourceSources.Organizer, null);
        foreach (var item in line.Items)
        {
            if (!live.TryGetValue(item.EquipmentId, out var found) || !found.IsActive || ResourceRules.Match(need, found) == 0)
            {
                return new ResourceLineOutcome(line.NeedKey, ResourceOutcomes.Refused, [], null, ProblemTypes.NotFound,
                    "An item is not an active catalog item that matches this need.");
            }
        }

        try
        {
            var made = await allocations.CreateAsync(eventId, [.. line.Items.Select(i => new AllocationItemCommand(i.EquipmentId, i.Quantity))],
                from, to, ct);
            return new ResourceLineOutcome(line.NeedKey, ResourceOutcomes.Held,
                [.. made.Allocations.Select(a => new AllocationHold(a.Id, a.EquipmentId, a.EquipmentName, a.Quantity, a.HoldExpiresAt, a.Cost.Amount))],
                made.TotalCost, null, null);
        }
        catch (ProblemException ex) when (ex.Status < 500)
        {
            db.ChangeTracker.Clear();
            return new ResourceLineOutcome(line.NeedKey,
                ex.Slug == ProblemTypes.InsufficientStock ? ResourceOutcomes.Shortage : ResourceOutcomes.Refused, [], null, ex.Slug, ex.Message);
        }
    }

    /// <summary>Availability, prices and costs of a stored list as they are now; <c>changed</c> when something no longer holds.</summary>
    private static (IReadOnlyList<ResourceLine> Lines, bool Changed) Refresh(
        IReadOnlyList<ResourceLine> lines, IReadOnlyDictionary<Guid, CatalogItem> live, ResourcePricing price)
    {
        var changed = false;
        var result = new List<ResourceLine>(lines.Count);
        foreach (var line in lines)
        {
            var items = new List<ResourceItem>(line.Items.Count);
            foreach (var item in line.Items)
            {
                if (!live.TryGetValue(item.EquipmentId, out var now) || !now.IsActive)
                {
                    changed = true;
                    continue;
                }

                var fresh = ResourceRules.ItemOf(now, item.Rank, item.Quantity, price, item.Reason, item.Caveats, item.SubstitutionNote);
                changed |= fresh.Shortage > item.Shortage || fresh.Available != item.Available;
                items.Add(fresh);
            }

            var alternatives = line.Alternatives.Where(a => live.TryGetValue(a.EquipmentId, out var n) && n.IsActive)
                .Select(a => ResourceRules.AlternativeOf(live[a.EquipmentId])).ToList();
            result.Add(ResourceRules.Assemble(new ResourceNeed(line.NeedKey, line.Label, line.RequestedQuantity, line.Source, line.Notes),
                line.BaselineQuantity, line.Band, items, alternatives, line.Note));
        }

        return (result, changed);
    }

    private static ResourceProposalResponse Response(
        Guid eventId, string provenance, TimeWindowDto window, string currency, int attendees, IReadOnlyList<ResourceLine> lines,
        ResourceExclusions exclusions, string? note, AiAssistState ai, ResourceFilters filters, bool stale, DateTime now)
    {
        var total = lines.Sum(l => Money.TryParse(l.LineTotal, out var v) ? v : 0m);
        return new ResourceProposalResponse(eventId, provenance, window, currency, attendees, lines, Money.Format(total),
            lines.Sum(l => l.Shortage), exclusions, note, ai, filters, stale, now);
    }

    private sealed record LatestRun(AiWorkflow Run, ResourceRunFacts Facts);

    private async Task<LatestRun?> LatestRunAsync(Guid eventId, CancellationToken ct)
    {
        var run = await (from w in db.AiWorkflows.AsNoTracking()
                         where w.EventId == eventId && w.Kind == AiWorkflowKinds.ResourceSearch
                         orderby w.CreatedAt descending
                         select w).FirstOrDefaultAsync(ct);
        if (run is null)
        {
            return null;
        }

        var snapshot = await ResourceRuns.SnapshotAsync(db, run.Id, ct);
        return snapshot is null ? null : new LatestRun(run, snapshot.Facts);
    }

    private async Task<AiAssistState> AiStateAsync(LatestRun? latest, CancellationToken ct)
    {
        if (latest is null)
        {
            return new AiAssistState(runs.IsEnabled ? "none" : "not_enabled", null, null, null);
        }

        var run = latest.Run;
        switch (run.Status)
        {
            case AiWorkflowStatus.Queued:
                return new AiAssistState("queued", run.Id, null, null);
            case AiWorkflowStatus.Running:
                return new AiAssistState("running", run.Id, null, null);
            case AiWorkflowStatus.Failed or AiWorkflowStatus.TimedOut:
                return new AiAssistState("failed", run.Id, null, run.Error ?? "The AI run failed.");
            case AiWorkflowStatus.Cancelled:
                return new AiAssistState("failed", run.Id, null, "The AI run was cancelled.");
        }

        var proposal = await db.AiProposals.AsNoTracking().Where(p => p.WorkflowId == run.Id).OrderByDescending(p => p.Version)
            .Select(p => new { p.Id, p.Status }).FirstOrDefaultAsync(ct);
        if (proposal is null)
        {
            return new AiAssistState("running", run.Id, null, null);
        }

        switch (proposal.Status)
        {
            case AiProposalStatus.Validated:
                return new AiAssistState("ready", run.Id, proposal.Id, null);
            case AiProposalStatus.Invalid:
            {
                var failed = await db.AiValidationResults.AsNoTracking()
                    .Where(v => v.ProposalId == proposal.Id && !v.Passed && v.Severity == ValidationSeverity.Blocking)
                    .OrderBy(v => v.Id).Select(v => v.Message).ToListAsync(ct);
                return new AiAssistState("rejected", run.Id, proposal.Id, string.Join(" ", failed.Take(3)));
            }

            default:
                return new AiAssistState("none", run.Id, proposal.Id, null);
        }
    }
}
