using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

public static class AiAuditActions
{
    public const string RunEntity = "AiRun";
    public const string RunQueued = "ai.run_queued";
    public const string RunCancelled = "ai.run_cancelled";
    public const string RunRetried = "ai.run_retried";
    public const string RunFailed = "ai.run_failed";
    public const string ProposalSubmitted = "ai.proposal_submitted";
    public const string VenueRunQueued = "ai.venue_run_queued";
    public const string ResourceRunQueued = "ai.resource_run_queued";
    public const string ResourceAllocationRequested = "ai.resource_allocation_requested";
    public const string BudgetRunQueued = "ai.budget_run_queued";
    public const string BudgetFixApplied = "ai.budget_fix_applied";
    public const string WorkflowStageStarted = "ai.workflow_stage_started";
    public const string WorkflowCancelled = "ai.workflow_cancelled";
    public const string ProposalAccepted = "ai.proposal_accepted";
    public const string ProposalRejected = "ai.proposal_rejected";
    public const string ProposalEntity = "AiProposal";
}

/// <summary>Queues runs: the run row and its dispatch message are written in the caller's transaction.</summary>
public sealed class AiRunQueue(
    EventFlowDbContext db, AuditWriter audit, IOptions<AiServiceOptions> options, TimeProvider timeProvider,
    IHttpContextAccessor http)
{
    public bool IsEnabled => options.Value.IsConfigured;

    /// <summary>
    /// The caller holds the event row lock. An event has at most one active run per kind, so an older Queued or Running
    /// run of the SAME kind is cancelled when <paramref name="cancelActive"/> is set (the newer request replaces it); runs
    /// of other kinds are never touched.
    /// </summary>
    public async Task<AiWorkflow> QueueAsync(
        Guid eventId, Guid eventRequestId, Guid userId, CancellationToken ct, bool cancelActive = true,
        string kind = AiWorkflowKinds.Planning)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cap = options.Value.MaxRunsPerEventPerDay;
        var since = now.AddHours(-24);
        if (await db.AiWorkflows.CountAsync(w => w.EventId == eventId && w.CreatedAt >= since, ct) >= cap)
        {
            throw new ProblemException(StatusCodes.Status429TooManyRequests, ProblemTypes.AiEventCap,
                "AI quota reached, try later. This event has used its AI runs for the last 24 hours; the rule-based results are still available.",
                new Dictionary<string, object?> { ["limit"] = cap, ["windowHours"] = 24 });
        }

        var active = cancelActive
            ? await db.AiWorkflows.FromSql(
                    $"SELECT w.*, w.xmin FROM ai_workflows w WHERE w.event_id = {eventId} AND w.kind = {kind} AND w.status IN ('Queued', 'Running') FOR UPDATE")
                .ToListAsync(ct)
            : [];
        foreach (var old in active)
        {
            old.Cancel(now);
            audit.Add(AiAuditActions.RunCancelled, AiAuditActions.RunEntity, old.Id.ToString(), userId,
                new { eventId, reason = "superseded" });
        }

        if (active.Count > 0)
        {
            await db.SaveChangesAsync(ct); // before the insert: the one-active-run index
        }

        var run = new AiWorkflow
        {
            EventId = eventId,
            EventRequestId = eventRequestId,
            Kind = kind,
            TriggeredBy = userId,
            CorrelationId = http.HttpContext?.TraceIdentifier is { Length: > 0 and <= 64 } id ? id : Guid.NewGuid().ToString("N"),
        };
        db.AiWorkflows.Add(run);
        run.DispatchId = Dispatch(run.Id, now);
        audit.Add(AiAuditActions.RunQueued, AiAuditActions.RunEntity, run.Id.ToString(), userId, new { eventId, eventRequestId });
        await db.SaveChangesAsync(ct);
        return run;
    }

    /// <summary>A new dispatch message for the run; its id is the idempotency key of this attempt.</summary>
    public Guid Dispatch(Guid runId, DateTime now) =>
        Outbox.Add(db, AiMessageTypes.RunRequested, new { runId }, now).Id;
}
