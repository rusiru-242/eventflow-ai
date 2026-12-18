using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>One stage of the guided AI-assisted setup: where its latest run stands. Stage and provenance are facts read from the runs.</summary>
public sealed record WorkflowStage(
    string Kind, string Title, string Status, string? Provenance, Guid? RunId, Guid? ProposalId, DateTime? QueuedAt, DateTime? StartedAt,
    DateTime? FinishedAt, int Attempts, int Progress, string? Message, string Link);

/// <summary>A human step the workflow waits for. <c>done</c> is read from the real bookings, plan and budget, never from a flag.</summary>
public sealed record WorkflowCheckpoint(string Key, string Title, bool Done, string Detail);

public sealed record WorkflowQuota(int Used, int Cap, int Remaining, int WindowHours);

/// <summary>The derived workflow view of an event: stages in order, human checkpoints, the AI quota and a suggested next action.</summary>
public sealed record AiWorkflowView(
    Guid EventId, bool AiEnabled, IReadOnlyList<WorkflowStage> Stages, IReadOnlyList<WorkflowCheckpoint> Checkpoints, WorkflowQuota Quota,
    string? NextAction, bool HasActiveRuns, string Note);

public sealed record WorkflowStartRequest(IReadOnlyList<string>? Kinds);

/// <summary>The outcome of asking for one stage: started with its run, or refused with the reason (other stages are not affected).</summary>
public sealed record WorkflowStartOutcome(string Kind, bool Started, Guid? RunId, string? ProblemType, string? Message);

public sealed record WorkflowStartResponse(IReadOnlyList<WorkflowStartOutcome> Outcomes, AiWorkflowView Workflow);

public sealed record WorkflowCancelResponse(int Cancelled, IReadOnlyList<Guid> RunIds, AiWorkflowView Workflow);

/// <summary>
/// The deterministic orchestrator of the guided AI-assisted setup (ADR 0009). It owns no state of its own: the workflow is the
/// order of the existing runs (planning, then venue and equipment together, then the budget check) read from
/// <c>ai_workflows</c>, proposals and the bookings. It never advances by itself and no model steers it: a person asks for each
/// stage, accepts each proposal and holds each booking. Starting a stage goes through the same services as the single-agent
/// endpoints, so every permission, validation, per-kind and per-event cap applies. A failed stage never blocks the others.
/// </summary>
public sealed class AiWorkflowService(
    EventFlowDbContext db, EventAccess access, AiRunQueue runs, AiRunService runService, VenueShortlistService venues,
    ResourcePlanService resources, BudgetAdviceService budget, AuditWriter audit, IOptions<AiServiceOptions> options, TimeProvider timeProvider)
{
    private static readonly string[] Order = [AiWorkflowKinds.Planning, AiWorkflowKinds.VenueSearch, AiWorkflowKinds.ResourceSearch, AiWorkflowKinds.BudgetCheck];

    private static string Title(string kind) => kind switch
    {
        AiWorkflowKinds.Planning => "Plan",
        AiWorkflowKinds.VenueSearch => "Venue shortlist",
        AiWorkflowKinds.ResourceSearch => "Equipment list",
        _ => "Budget check",
    };

    private static string Link(Guid eventId, string kind) => kind switch
    {
        AiWorkflowKinds.Planning => $"/organizer/events/{eventId}/planning",
        AiWorkflowKinds.VenueSearch => $"/organizer/events/{eventId}/venue-shortlist",
        AiWorkflowKinds.ResourceSearch => $"/organizer/events/{eventId}/equipment-list",
        _ => $"/organizer/events/{eventId}/budget-check",
    };

    public async Task<AiWorkflowView> GetAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(eventId, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-24);
        var cap = options.Value.MaxRunsPerEventPerDay;

        var rows = await db.AiWorkflows.AsNoTracking().Where(w => w.EventId == eventId).OrderByDescending(w => w.CreatedAt).ThenByDescending(w => w.Id)
            .ToListAsync(ct);
        var used = rows.Count(w => w.CreatedAt >= since);
        var enabled = runs.IsEnabled;

        var stages = new List<WorkflowStage>();
        foreach (var kind in Order)
        {
            var latest = rows.FirstOrDefault(w => w.Kind == kind);
            var state = await AiRunStates.ForAsync(db, enabled, latest, ct);
            var status = latest is null ? "not_started" : state.State switch
            {
                "none" => "ready",
                "failed" => latest.Status == AiWorkflowStatus.Cancelled ? "cancelled" : "failed",
                var s => s,
            };
            var provenance = status == "ready" ? "ai_assisted" : kind == AiWorkflowKinds.Planning ? null : "rule_based";
            stages.Add(new WorkflowStage(kind, Title(kind), status, provenance, latest?.Id, state.ProposalId, latest?.CreatedAt, latest?.StartedAt,
                latest?.FinishedAt, latest?.AttemptCount ?? 0, latest?.ProgressPercent ?? 0, status is "failed" or "rejected" or "cancelled" ? state.Message : null,
                Link(eventId, kind)));
        }

        var planProposal = stages[0].ProposalId is { } pid
            ? await db.AiProposals.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Status).FirstOrDefaultAsync(ct)
            : (AiProposalStatus?)null;
        var planAccepted = await db.AiProposals.AsNoTracking().AnyAsync(p => p.EventId == eventId &&
            (p.Status == AiProposalStatus.Approved || p.Status == AiProposalStatus.Executed) &&
            db.AiWorkflows.Any(w => w.Id == p.WorkflowId && w.Kind == AiWorkflowKinds.Planning), ct);
        var venueHeld = await db.VenueReservations.AsNoTracking().AnyAsync(r => r.EventId == eventId && (r.Status == BookingStatus.Held || r.Status == BookingStatus.Confirmed), ct);
        var equipment = await db.ResourceAllocations.AsNoTracking().AnyAsync(r => r.EventId == eventId && (r.Status == BookingStatus.Held || r.Status == BookingStatus.Confirmed), ct);
        var budgetReviewed = stages[3].Status == "ready" || (await BudgetOkAsync(eventId, ct));

        var checkpoints = new List<WorkflowCheckpoint>
        {
            new("plan_accepted", "You accept a plan", planAccepted, planAccepted ? "A plan was accepted." : "Review the AI plan and accept or reject it yourself."),
            new("venue_held", "You hold a venue", venueHeld, venueHeld ? "A venue is held or confirmed." : "Choose a venue from the shortlist and request the hold."),
            new("equipment_requested", "You request equipment", equipment, equipment ? "Equipment is held or confirmed." : "Request holds for the equipment list."),
            new("budget_reviewed", "You review the budget check", budgetReviewed, budgetReviewed ? "The budget has no blocking failure." : "Review the rules and apply fixes yourself."),
        };
        _ = planProposal;

        var next = !enabled ? null
            : stages[0].Status is "not_started" or "failed" or "cancelled" ? AiWorkflowKinds.Planning
            : !planAccepted ? "accept_plan"
            : stages[1].Status == "not_started" || stages[2].Status == "not_started" ? "venue_and_equipment"
            : !venueHeld || !equipment ? "hold_bookings"
            : stages[3].Status == "not_started" && !budgetReviewed ? AiWorkflowKinds.BudgetCheck
            : null;

        return new AiWorkflowView(eventId, enabled, stages, checkpoints, new WorkflowQuota(used, cap, Math.Max(0, cap - used), 24), next,
            rows.Any(w => w.IsActive),
            "Every stage is optional and every step needs you. The AI proposes; the backend's rules decide; nothing is booked or approved by AI.");
    }

    private async Task<bool> BudgetOkAsync(Guid eventId, CancellationToken ct)
    {
        try
        {
            var check = await budget.GetAsync(eventId, rulesOnly: true, ct);
            return !check.HasBlockingFailures && check.Rules.Count > 0;
        }
        catch (ProblemException)
        {
            return false;
        }
    }

    /// <summary>Starts the venue, equipment and budget stages that were asked for, each on its own: one refusal never stops another.</summary>
    public async Task<WorkflowStartResponse> StartAsync(Guid eventId, WorkflowStartRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var kinds = (request.Kinds ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (kinds.Count == 0 || kinds.Any(k => k is not (AiWorkflowKinds.VenueSearch or AiWorkflowKinds.ResourceSearch or AiWorkflowKinds.BudgetCheck)))
        {
            throw ProblemException.Validation("kinds",
                "Ask for venue_search, resource_search and/or budget_check. The plan is requested on the planning form.");
        }

        await access.LoadAsync(eventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        var outcomes = new List<WorkflowStartOutcome>();
        foreach (var kind in kinds)
        {
            try
            {
                var runId = kind switch
                {
                    AiWorkflowKinds.VenueSearch => (await venues.QueueRunAsync(eventId, new VenueShortlistRunInput(), ct)).RunId,
                    AiWorkflowKinds.ResourceSearch => (await resources.QueueRunAsync(eventId, new ResourceRunInput(), ct)).RunId,
                    _ => (await budget.QueueRunAsync(eventId, ct)).RunId,
                };
                audit.Add(AiAuditActions.WorkflowStageStarted, AiAuditActions.RunEntity, runId.ToString(), access.UserId, new { eventId, kind });
                await db.SaveChangesAsync(ct);
                outcomes.Add(new WorkflowStartOutcome(kind, true, runId, null, null));
            }
            catch (ProblemException ex)
            {
                db.ChangeTracker.Clear();
                outcomes.Add(new WorkflowStartOutcome(kind, false, null, ex.Slug, ex.Message));
            }
        }

        return new WorkflowStartResponse(outcomes, await GetAsync(eventId, ct));
    }

    /// <summary>Cancels every active run of the event. Holds, allocations, accepted plans and budget lines stay exactly as they are.</summary>
    public async Task<WorkflowCancelResponse> CancelAllAsync(Guid eventId, CancellationToken ct)
    {
        await access.LoadAsync(eventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        var active = await db.AiWorkflows.AsNoTracking()
            .Where(w => w.EventId == eventId && (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running))
            .Select(w => w.Id).ToListAsync(ct);
        var cancelled = new List<Guid>();
        foreach (var id in active)
        {
            try
            {
                await runService.CancelAsync(id, ct);
                cancelled.Add(id);
            }
            catch (ProblemException)
            {
                // finished in the meantime: nothing to cancel
                db.ChangeTracker.Clear();
            }
        }

        if (cancelled.Count > 0)
        {
            audit.Add(AiAuditActions.WorkflowCancelled, AiAuditActions.RunEntity, eventId.ToString(), access.UserId, new { eventId, runs = cancelled });
            await db.SaveChangesAsync(ct);
        }

        return new WorkflowCancelResponse(cancelled.Count, cancelled, await GetAsync(eventId, ct));
    }
}
