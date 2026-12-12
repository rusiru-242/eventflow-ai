using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Releases expired equipment holds: <c>Held</c> allocations whose <c>hold_expires_at</c> has passed become
/// <c>Released</c>, oldest first (<c>ix_resource_allocations_hold_expiry</c>), each with an <c>allocation.expired</c>
/// audit row and outbox message. Runs under the job lock; the equipment row lock and the conditional UPDATE in
/// <see cref="AllocationLedger"/> also make a hold released by an allocation request in parallel count only once.
/// </summary>
public sealed class ReleaseExpiredAllocationHoldsJob(TimeProvider timeProvider) : IRecurringJob
{
    public const string JobName = "ReleaseExpiredAllocationHolds";

    public string Name => JobName;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var ledger = services.GetRequiredService<AllocationLedger>();
        var released = await ledger.ReleaseExpiredAsync(null, timeProvider.GetUtcNow().UtcDateTime, batchSize, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new JobBatchResult(released.Count, released.Count == batchSize);
    }
}
