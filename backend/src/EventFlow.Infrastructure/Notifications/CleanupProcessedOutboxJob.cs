using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// Retention (DATABASE_DESIGN.md Q15): deletes processed outbox rows older than <c>Notifications:OutboxRetention</c>
/// (30 days, never less than 7: the approval reminder job finds earlier reminders in the outbox), oldest first, one
/// batch per transaction. Unprocessed and dead-letter rows are never deleted.
/// </summary>
public sealed class CleanupProcessedOutboxJob(TimeProvider timeProvider, IOptions<NotificationOptions> options) : IRecurringJob
{
    public const string JobName = "CleanupProcessedOutbox";

    public string Name => JobName;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var retention = options.Value.OutboxRetention < NotificationOptions.MinimumOutboxRetention
            ? NotificationOptions.MinimumOutboxRetention
            : options.Value.OutboxRetention;
        var cutoff = timeProvider.GetUtcNow().UtcDateTime - retention;
        var deleted = await db.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM outbox_messages
              WHERE id IN (
                    SELECT id FROM outbox_messages
                     WHERE processed_at IS NOT NULL AND processed_at < {cutoff}
                     ORDER BY processed_at
                     LIMIT {batchSize}
                       FOR UPDATE SKIP LOCKED)
             """, cancellationToken);
        return new JobBatchResult(deleted, deleted == batchSize);
    }
}
