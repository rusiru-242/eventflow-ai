using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// Sends queued runs to the AI service (docs/SYSTEM_ARCHITECTURE.md, AI run lifecycle). Each batch:
/// <list type="number">
/// <item>fails running runs that stopped reporting;</item>
/// <item>leases due <c>ai.run_requested</c> messages (<c>FOR UPDATE SKIP LOCKED</c>) and commits, so no lock is held
/// while calling;</item>
/// <item>calls the service once per message and records the outcome: accepted, retried with exponential backoff, or the
/// run failed after <see cref="AiServiceOptions.MaxDispatchAttempts"/>.</item>
/// </list>
/// After <see cref="AiServiceOptions.CircuitFailureThreshold"/> failed calls in a row nothing is sent for
/// <see cref="AiServiceOptions.CircuitBreakDuration"/>; then one call tests the service again.
/// </summary>
public sealed partial class AiRunDispatcherJob(
    AiDispatchSignal signal, TimeProvider timeProvider, IOptions<AiServiceOptions> options, ILogger<AiRunDispatcherJob> logger)
    : IConcurrentJob, ITriggeredJob
{
    public const string JobName = "AiRunDispatcher";
    private static readonly TimeSpan LeaseMargin = TimeSpan.FromSeconds(30);

    private int consecutiveFailures;
    private DateTime openUntil = DateTime.MinValue;

    public string Name => JobName;

    public IJobTrigger Trigger => signal;

    /// <summary>True while calls are paused after repeated failures.</summary>
    public bool IsCircuitOpen => timeProvider.GetUtcNow().UtcDateTime < openUntil;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            return new JobBatchResult(0, false);
        }

        var db = services.GetRequiredService<EventFlowDbContext>();
        await FailStalledAsync(db, services, cancellationToken);
        if (IsCircuitOpen)
        {
            return new JobBatchResult(0, false);
        }

        var leased = await LeaseAsync(db, batchSize, cancellationToken);
        var client = services.GetRequiredService<AiServiceClient>();
        var sent = 0;
        foreach (var messageId in leased)
        {
            if (IsCircuitOpen)
            {
                await ReleaseAsync(db, messageId, cancellationToken);
                continue;
            }

            await SendAsync(db, services, client, messageId, cancellationToken);
            sent++;
        }

        return new JobBatchResult(sent, leased.Count == batchSize && !IsCircuitOpen);
    }

    private async Task<List<Guid>> LeaseAsync(EventFlowDbContext db, int batchSize, CancellationToken cancellationToken) =>
        await db.InTransactionAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var due = await db.OutboxMessages.FromSql(
                    $"""
                     SELECT * FROM outbox_messages
                      WHERE processed_at IS NULL AND next_attempt_at <= {now} AND type = {AiMessageTypes.RunRequested}
                      ORDER BY next_attempt_at, id
                      LIMIT {batchSize}
                      FOR UPDATE SKIP LOCKED
                     """)
                .ToListAsync(ct);
            // Long enough for every call of this batch to time out; another instance takes over only after that.
            var lease = now + (options.Value.RequestTimeout * (due.Count + 1)) + LeaseMargin;
            due.ForEach(m => m.NextAttemptAt = lease);
            await db.SaveChangesAsync(ct);
            return due.Select(m => m.Id).ToList();
        }, cancellationToken);

    private async Task SendAsync(
        EventFlowDbContext db, IServiceProvider services, AiServiceClient client, Guid messageId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var message = await db.OutboxMessages.AsNoTracking().FirstAsync(m => m.Id == messageId, ct);
        using var payload = JsonDocument.Parse(message.Payload);
        var runId = payload.RootElement.GetProperty("runId").GetGuid();
        var run = await db.AiWorkflows.AsNoTracking().FirstOrDefaultAsync(w => w.Id == runId, ct);
        if (run is null || !run.IsActive || run.DispatchId != messageId)
        {
            await RecordAsync(db, services, messageId, runId, null, ct); // cancelled or replaced meanwhile: nothing to send
            return;
        }

        string? error = null;
        try
        {
            var venue = run.Kind == AiWorkflowKinds.VenueSearch ? (await VenueRuns.SnapshotAsync(db, run.Id, ct))?.Input : null;
            var resource = run.Kind == AiWorkflowKinds.ResourceSearch ? (await ResourceRuns.SnapshotAsync(db, run.Id, ct))?.Facts.Input : null;
            var budget = run.Kind == AiWorkflowKinds.BudgetCheck ? (await BudgetRuns.SnapshotAsync(db, run.Id, ct))?.Facts.Input : null;
            await client.StartRunAsync(new AiRunRequest(run.Id, messageId, run.EventId, run.CorrelationId ?? run.Id.ToString("N"), venue, resource, budget), ct);
            consecutiveFailures = 0;
        }
        catch (AiServiceException ex)
        {
            error = ex.Message;
            if (++consecutiveFailures >= options.Value.CircuitFailureThreshold)
            {
                openUntil = timeProvider.GetUtcNow().UtcDateTime + options.Value.CircuitBreakDuration;
                LogCircuitOpen(logger, consecutiveFailures, options.Value.CircuitBreakDuration);
                WakeAfter(options.Value.CircuitBreakDuration);
            }
        }

        await RecordAsync(db, services, messageId, runId, new Outcome(error), ct);
    }

    private sealed record Outcome(string? Error);

    private async Task RecordAsync(
        EventFlowDbContext db, IServiceProvider services, Guid messageId, Guid runId, Outcome? outcome, CancellationToken cancellationToken)
    {
        var retryIn = await db.InTransactionAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            var eventId = await db.AiWorkflows.AsNoTracking().Where(w => w.Id == runId).Select(w => (Guid?)w.EventId)
                .FirstOrDefaultAsync(ct);
            AiWorkflow? run = null;
            if (eventId is { } id)
            {
                await LockOrder.LockEventAsync(db, id, ct);
                run = await AiRunRows.LockAsync(db, runId, ct);
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var message = await db.OutboxMessages.FirstAsync(m => m.Id == messageId, ct);
            var current = run is { IsActive: true } && run.DispatchId == messageId ? run : null;
            TimeSpan? delay = null;
            if (outcome is null || (current is null && outcome.Error is null))
            {
                message.ProcessedAt = now;
            }
            else if (outcome.Error is null)
            {
                message.ProcessedAt = now;
                message.LastError = null;
                current!.AttemptCount = message.Attempts + 1;
                current.Error = null;
                current.Start(now);
            }
            else
            {
                message.Attempts++;
                message.LastError = outcome.Error;
                if (current is null)
                {
                    message.ProcessedAt = now;
                }
                else
                {
                    current.AttemptCount = message.Attempts;
                    current.Error = outcome.Error;
                    if (message.Attempts >= options.Value.MaxDispatchAttempts)
                    {
                        // The run records the failure (and can be retried), so the message is done, not a dead letter.
                        message.ProcessedAt = now;
                        current.Fail(outcome.Error, now);
                        services.GetRequiredService<AuditWriter>().Add(AiAuditActions.RunFailed, AiAuditActions.RunEntity,
                            current.Id.ToString(), null, new { current.EventId, attempts = message.Attempts });
                        Outbox.Add(db, OutboxTypes.AiRunFailed, new { eventId = current.EventId, runId = current.Id, kind = current.Kind }, now);
                    }
                    else
                    {
                        delay = options.Value.Backoff(message.Attempts);
                        message.NextAttemptAt = now + delay.Value;
                    }
                }

                LogFailed(logger, runId, message.Attempts, options.Value.MaxDispatchAttempts, outcome.Error);
            }

            await db.SaveChangesAsync(ct);
            return delay;
        }, cancellationToken);

        if (retryIn is { } wait)
        {
            WakeAfter(wait);
        }
    }

    private async Task ReleaseAsync(EventFlowDbContext db, Guid messageId, CancellationToken ct) =>
        await db.OutboxMessages.Where(m => m.Id == messageId && m.ProcessedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, openUntil), ct);

    /// <summary>A run that was accepted and then went silent (the service stopped or lost it) is failed, so it can be retried.</summary>
    private async Task FailStalledAsync(EventFlowDbContext db, IServiceProvider services, CancellationToken cancellationToken)
    {
        var limit = timeProvider.GetUtcNow().UtcDateTime - options.Value.RunTimeout;
        var stalled = await db.AiWorkflows.AsNoTracking()
            .Where(w => w.Status == AiWorkflowStatus.Running && w.UpdatedAt < limit)
            .Select(w => new { w.Id, w.EventId }).Take(100).ToListAsync(cancellationToken);
        foreach (var candidate in stalled)
        {
            await db.InTransactionAsync(async ct =>
            {
                db.ChangeTracker.Clear();
                await LockOrder.LockEventAsync(db, candidate.EventId, ct);
                var run = await AiRunRows.LockAsync(db, candidate.Id, ct);
                if (run is { Status: AiWorkflowStatus.Running } && run.UpdatedAt < limit)
                {
                    run.Fail("The AI service stopped reporting progress.", timeProvider.GetUtcNow().UtcDateTime);
                    services.GetRequiredService<AuditWriter>().Add(AiAuditActions.RunFailed, AiAuditActions.RunEntity,
                        run.Id.ToString(), null, new { run.EventId, reason = "stalled" });
                    Outbox.Add(db, OutboxTypes.AiRunFailed, new { eventId = run.EventId, runId = run.Id, kind = run.Kind }, timeProvider.GetUtcNow().UtcDateTime);
                    await db.SaveChangesAsync(ct);
                }

                return true;
            }, cancellationToken);
        }
    }

    // The interval is only a fallback poll (long in Development, to leave the database asleep), so retries wake the job.
    private void WakeAfter(TimeSpan delay) =>
        _ = Task.Delay(delay, timeProvider).ContinueWith(_ => signal.Kick(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI run {RunId} dispatch failed, attempt {Attempts} of {MaxAttempts}: {Error}")]
    private static partial void LogFailed(ILogger logger, Guid runId, int attempts, int maxAttempts, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI service circuit open after {Failures} failures; no calls for {Duration}")]
    private static partial void LogCircuitOpen(ILogger logger, int failures, TimeSpan duration);
}
