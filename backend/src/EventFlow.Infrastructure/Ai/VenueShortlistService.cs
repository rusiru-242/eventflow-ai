using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// The venue shortlist of an event. Always answers: the rule-based list is computed on the spot, and when a valid
/// AI-assisted result of the latest venue run exists it is returned instead (same shape, provenance
/// <c>ai_assisted</c>), with its availability checked again now. When the AI run fails, is rejected or hits its quota
/// the rule-based list is returned together with the reason. Reading and asking never reserve anything.
/// </summary>
public sealed class VenueShortlistService(
    EventFlowDbContext db, EventAccess access, VenueCandidateService candidates, AiRunQueue runs, AuditWriter audit,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions Json = StoredProposal.Json;

    public async Task<VenueShortlistResponse> GetAsync(Guid eventId, VenueShortlistFilters? filters, bool rulesOnly, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(eventId, ct);
        var latest = await LatestRunAsync(eventId, ct);
        var ai = await AiStateAsync(latest, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (!rulesOnly && ai.State == "ready" && latest is not null &&
            await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == ai.ProposalId, ct) is { } row &&
            StoredProposal.ToContract(row).VenueShortlist is { } section)
        {
            var ids = section.Entries.Select(e => e.VenueId).ToList();
            var free = await candidates.StillFreeAsync(ids, section.Window.From, section.Window.To, ct);
            var entries = section.Entries.Select(e => e with
            {
                Availability = free.Contains(e.VenueId) ? VenueAvailabilityStates.Available : VenueAvailabilityStates.Unavailable,
            }).ToList();
            var moved = ev.StartsAt is { } s && ev.EndsAt is { } e2 &&
                        (section.Window.From != s.AddMinutes(-section.Filters.SetupMinutes) ||
                         section.Window.To != e2.AddMinutes(section.Filters.TeardownMinutes));
            var snapshot = latest.Snapshot.Input;
            return new VenueShortlistResponse(eventId, ShortlistProvenance.AiAssisted, section.Window, snapshot.Event.Currency,
                snapshot.Event.ExpectedAttendance, snapshot.Event.BudgetCeiling, entries,
                new VenueExclusions(0, 0, 0, 0, 0, 0), section.Note, ai, section.Filters,
                Stale: moved || entries.Any(x => x.Availability == VenueAvailabilityStates.Unavailable), now);
        }

        var search = await candidates.SearchAsync(ev, filters, ct);
        return new VenueShortlistResponse(eventId, ShortlistProvenance.RuleBased, new TimeWindowDto(search.From, search.To), search.Currency,
            search.Attendees, search.PriceCeiling is { } c ? Money.Format(c) : null, search.Entries, search.Exclusions, null, ai,
            search.Filters, Stale: false, now);
    }

    /// <summary>Starts an AI run over the current candidates. Own events only; one active run per event.</summary>
    public async Task<VenueShortlistRunResult> QueueRunAsync(Guid eventId, VenueShortlistRunInput input, CancellationToken ct)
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
                $"Venues can be looked for while the event is Draft, ChangesRequested, UnderReview or Approved; it is {ev.Status}.",
                new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
        }

        var filters = new VenueShortlistFilters(input.Attendees, input.BudgetSharePercent, input.RequiredFeatures, input.SetupMinutes,
            input.TeardownMinutes);
        var search = await candidates.SearchAsync(ev, filters, ct);
        if (search.Entries.Count == 0)
        {
            throw ProblemException.Conflict(ProblemTypes.NoCandidates,
                "No venue passes the filters, so there is nothing for the AI to rank.",
                new Dictionary<string, object?> { ["exclusions"] = search.Exclusions });
        }

        var run = await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            await LockOrder.LockEventAsync(db, eventId, c);
            if (await db.AiWorkflows.AnyAsync(w => w.EventId == eventId && w.Kind == AiWorkflowKinds.VenueSearch &&
                    (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running), c))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    "A venue run for this event is still in progress. Wait for it to finish, or cancel it.");
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var request = await db.EventRequests.Where(r => r.EventId == eventId).OrderByDescending(r => r.Version).FirstOrDefaultAsync(c);
            if (request is null)
            {
                // The run lifecycle hangs on a request. Without a saved one, a plain version is written, so the run has its place.
                request = new EventRequest
                {
                    EventId = eventId, Version = 1, Objectives = "Find a venue for this event.",
                    Requirements = """{"format":"InPerson","requiredVenueFeatures":[],"equipmentWishes":[]}""",
                    ExpectedAttendance = search.Attendees, SubmittedBy = access.UserId, SubmittedAt = now,
                };
                db.EventRequests.Add(request);
                await db.SaveChangesAsync(c);
            }

            var workflow = await runs.QueueAsync(eventId, request.Id, access.UserId, c, cancelActive: false, kind: AiWorkflowKinds.VenueSearch);
            var description = AiText.ForModel(ev.Description, 600);
            var budget = search.PriceCeiling is { } ceiling ? Money.Format(ceiling) : null;
            var run = new AiVenueRunInput(
                new AiVenueEvent(AiText.ForModel(ev.Title, 200) ?? "Event", description, null, search.Attendees, ev.TimeZone,
                    search.Currency, budget),
                new TimeWindowDto(search.From, search.To), search.Filters, search.ForModel);
            db.AiWorkflowSteps.Add(new AiWorkflowStep
            {
                WorkflowId = workflow.Id, StepKey = AiRunKinds.VenueStepKey, Agent = AiRunKinds.VenueStepAgent,
                Status = AiStepStatus.Pending, Summary = VenueRuns.Serialize(run, search.Entries),
            });
            audit.Add(AiAuditActions.VenueRunQueued, AiAuditActions.RunEntity, workflow.Id.ToString(), access.UserId,
                new { eventId, candidates = search.Entries.Count });
            await db.SaveChangesAsync(c);
            return workflow;
        }, ct);
        return new VenueShortlistRunResult(run.Id, search.Entries.Count);
    }

    private sealed record LatestRun(AiWorkflow Run, VenueRunSnapshot Snapshot);

    private async Task<LatestRun?> LatestRunAsync(Guid eventId, CancellationToken ct)
    {
        var run = await (from w in db.AiWorkflows.AsNoTracking()
                         where w.EventId == eventId && w.Kind == AiWorkflowKinds.VenueSearch
                         orderby w.CreatedAt descending
                         select w).FirstOrDefaultAsync(ct);
        if (run is null)
        {
            return null;
        }

        var snapshot = await VenueRuns.SnapshotAsync(db, run.Id, ct);
        return snapshot is null ? null : new LatestRun(run, snapshot);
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
