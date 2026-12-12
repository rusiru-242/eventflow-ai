using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Releases expired venue holds: <c>Held</c> reservations whose <c>hold_expires_at</c> has passed become
/// <c>Released</c>, oldest first (<c>ix_venue_reservations_hold_expiry</c>), each with a <c>reservation.expired</c> audit
/// row (from Held to Released) and outbox message. Runs under the job lock; the per-venue lock and the conditional
/// UPDATE in <see cref="ReservationLedger"/> also make a hold released by a booking in parallel count only once.
/// </summary>
public sealed class ReleaseExpiredVenueHoldsJob(TimeProvider timeProvider) : IRecurringJob
{
    public const string JobName = "ReleaseExpiredVenueHolds";

    public string Name => JobName;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var ledger = services.GetRequiredService<ReservationLedger>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var released = await ledger.ReleaseExpiredAsync(null, now, batchSize, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new JobBatchResult(released.Count, released.Count == batchSize);
    }
}
