using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;

namespace EventFlow.Infrastructure.Venues;

/// <summary>One reservation whose status a bulk operation changed.</summary>
public sealed record ReservationChange(Guid Id, Guid VenueId, Guid EventId, DateTime From, DateTime To, BookingStatus PreviousStatus);

/// <summary>
/// Bulk reservation status changes (hold expiry, event cancellation or deletion), with an audit row and an outbox
/// message per reservation. Must run inside a transaction.
/// <para>
/// <b>Lock order.</b> Every reservation status change in the API takes the venue's advisory lock
/// (<see cref="RawSql.LockVenueAsync"/>, the same key the block/reservation trigger uses) <i>before</i> it touches
/// reservation rows, and bulk operations take several venues in ascending id order. Bookings take the event row
/// first, then the venue. With one order everywhere, these writers cannot deadlock each other.
/// </para>
/// </summary>
public sealed class ReservationLedger(EventFlowDbContext db, AuditWriter audit)
{
    private sealed record Candidate(Guid Id, Guid VenueId);

    /// <summary>
    /// Releases expired holds (<c>Held</c> with <c>hold_expires_at &lt;= now</c>), oldest first: of one venue when
    /// <paramref name="venueId"/> is set, else across venues up to <paramref name="limit"/>. Each hold is released once
    /// even if two callers race (the UPDATE re-checks the status under the venue lock).
    /// </summary>
    public async Task<IReadOnlyList<ReservationChange>> ReleaseExpiredAsync(
        Guid? venueId, DateTime now, int limit, Guid? actorId, CancellationToken ct)
    {
        var candidates = await RawSql.QueryAsync(db,
            venueId is null
                ? "SELECT id, venue_id FROM venue_reservations WHERE status = 'Held' AND hold_expires_at <= @p0 ORDER BY hold_expires_at, id LIMIT @p1"
                : "SELECT id, venue_id FROM venue_reservations WHERE status = 'Held' AND hold_expires_at <= @p0 AND venue_id = @p2 ORDER BY hold_expires_at, id LIMIT @p1",
            venueId is null ? [now, limit] : [now, limit, venueId.Value],
            r => new Candidate(r.GetGuid(0), r.GetGuid(1)), ct);

        var changes = await ChangeAsync(candidates, BookingStatus.Released, "status = 'Held' AND hold_expires_at <= @p2", now, actorId, ct);
        foreach (var change in changes)
        {
            audit.Add(VenueAuditActions.ReservationExpired, VenueAuditActions.ReservationEntity, change.Id.ToString(), actorId,
                new { from = nameof(BookingStatus.Held), to = nameof(BookingStatus.Released), reason = "hold_expired", change.VenueId, change.EventId });
            Outbox.Add(db, OutboxTypes.ReservationExpired, Payload(change, "hold_expired"), now);
        }

        return changes;
    }

    /// <summary>Ends every Held or Confirmed reservation of an event (Cancelled when the event is cancelled, Released when it is deleted).</summary>
    public async Task<IReadOnlyList<ReservationChange>> EndForEventAsync(
        Guid eventId, BookingStatus to, string reason, DateTime now, Guid? actorId, CancellationToken ct)
    {
        var candidates = await RawSql.QueryAsync(db,
            "SELECT id, venue_id FROM venue_reservations WHERE event_id = @p0 AND status IN ('Held', 'Confirmed')",
            [eventId], r => new Candidate(r.GetGuid(0), r.GetGuid(1)), ct);

        var changes = await ChangeAsync(candidates, to, "status IN ('Held', 'Confirmed')", now, actorId, ct);
        var (action, type) = to == BookingStatus.Cancelled
            ? (VenueAuditActions.ReservationCancelled, OutboxTypes.ReservationCancelled)
            : (VenueAuditActions.ReservationReleased, OutboxTypes.ReservationReleased);
        foreach (var change in changes)
        {
            audit.Add(action, VenueAuditActions.ReservationEntity, change.Id.ToString(), actorId,
                new { from = change.PreviousStatus.ToString(), to = to.ToString(), reason, change.VenueId, change.EventId });
            Outbox.Add(db, type, Payload(change, reason), now);
        }

        return changes;
    }

    internal static object Payload(ReservationChange change, string reason) =>
        new { reservationId = change.Id, change.VenueId, change.EventId, from = change.From, to = change.To, reason };

    /// <summary>Locks the venues in ascending order, then changes the rows that still match <paramref name="condition"/> (which may use @p2 = now).</summary>
    private async Task<List<ReservationChange>> ChangeAsync(
        IReadOnlyList<Candidate> candidates, BookingStatus to, string condition, DateTime now, Guid? actorId, CancellationToken ct)
    {
        var changes = new List<ReservationChange>();
        foreach (var venueId in LockOrder.Ascending(candidates.Select(c => c.VenueId)))
        {
            await RawSql.LockVenueAsync(db, venueId, ct);
            var ids = candidates.Where(c => c.VenueId == venueId).Select(c => c.Id).ToArray();
            changes.AddRange(await RawSql.QueryAsync(db,
                $"""
                 UPDATE venue_reservations r
                    SET status = @p1, updated_at = @p2, updated_by = @p3::uuid
                   FROM (SELECT id, status AS previous FROM venue_reservations WHERE id = ANY(@p0) FOR UPDATE) o
                  WHERE r.id = o.id AND r.{condition}
                 RETURNING r.id, r.venue_id, r.event_id, lower(r.during), upper(r.during), o.previous
                 """,
                [ids, to.ToString(), now, actorId],
                r => new ReservationChange(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), VenueConflicts.Utc(r.GetDateTime(3)),
                    VenueConflicts.Utc(r.GetDateTime(4)), Enum.Parse<BookingStatus>(r.GetString(5))), ct));
        }

        return changes;
    }
}
