using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Deletes expired <c>idempotency_keys</c> rows in batches (oldest first, <c>ix_idempotency_keys_expires_at</c>).
/// Rows that have not expired are never touched; <c>SKIP LOCKED</c> leaves rows another transaction is using alone.
/// </summary>
public sealed class CleanupIdempotencyKeysJob(TimeProvider timeProvider) : IRecurringJob
{
    public const string JobName = "CleanupIdempotencyKeys";

    public string Name => JobName;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var deleted = await db.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM idempotency_keys
              WHERE (key, user_id) IN (
                    SELECT key, user_id FROM idempotency_keys
                     WHERE expires_at <= {now}
                     ORDER BY expires_at
                     LIMIT {batchSize}
                       FOR UPDATE SKIP LOCKED)
             """, cancellationToken);
        return new JobBatchResult(deleted, deleted == batchSize);
    }
}
