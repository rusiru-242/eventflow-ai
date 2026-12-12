using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Infrastructure.Resources;

/// <summary>One allocation whose status a bulk operation changed.</summary>
public sealed record AllocationChange(
    Guid Id, Guid EquipmentId, Guid EventId, int Quantity, DateTime From, DateTime To, BookingStatus PreviousStatus);

/// <summary>
/// Bulk allocation status changes (hold expiry, event cancellation or deletion), each with an audit row and an outbox
/// message. Must run inside a transaction. It locks the equipment rows (ascending, one statement) before it touches
/// allocation rows, as <see cref="LockOrder"/> requires; callers that hold the event row or venue locks have taken
/// them first.
/// </summary>
public sealed class AllocationLedger(EventFlowDbContext db, AuditWriter audit)
{
    private sealed record Candidate(Guid Id, Guid EquipmentId);

    /// <summary>
    /// Releases expired holds (<c>Held</c> with <c>hold_expires_at &lt;= now</c>), oldest first: of the given items, or
    /// across all items up to <paramref name="limit"/>. The UPDATE re-checks the status under the lock, so two callers
    /// racing for the same hold release it once.
    /// </summary>
    public async Task<IReadOnlyList<AllocationChange>> ReleaseExpiredAsync(
        IReadOnlyCollection<Guid>? equipmentIds, DateTime now, int limit, Guid? actorId, CancellationToken ct)
    {
        var candidates = await RawSql.QueryAsync(db,
            """
            SELECT id, equipment_id FROM resource_allocations
             WHERE status = 'Held' AND hold_expires_at <= @p0 AND (@p2::uuid[] IS NULL OR equipment_id = ANY(@p2))
             ORDER BY hold_expires_at, id
             LIMIT @p1
            """,
            [now, limit, equipmentIds?.ToArray()], r => new Candidate(r.GetGuid(0), r.GetGuid(1)), ct);

        var changes = await ChangeAsync(candidates, "status = 'Held' AND hold_expires_at <= @p1", now, actorId, ct);
        foreach (var change in changes)
        {
            audit.Add(ResourceAuditActions.AllocationExpired, ResourceAuditActions.AllocationEntity, change.Id.ToString(), actorId,
                new { from = nameof(BookingStatus.Held), to = nameof(BookingStatus.Released), reason = "hold_expired", change.EquipmentId, change.EventId });
            Outbox.Add(db, OutboxTypes.AllocationExpired, Payload(change, "hold_expired"), now);
        }

        return changes;
    }

    /// <summary>Releases every Held or Confirmed allocation of an event (cancelled or deleted), even with equipment still out.</summary>
    public async Task<IReadOnlyList<AllocationChange>> EndForEventAsync(Guid eventId, string reason, DateTime now, Guid? actorId, CancellationToken ct)
    {
        var candidates = await RawSql.QueryAsync(db,
            "SELECT id, equipment_id FROM resource_allocations WHERE event_id = @p0 AND status IN ('Held', 'Confirmed')",
            [eventId], r => new Candidate(r.GetGuid(0), r.GetGuid(1)), ct);

        var changes = await ChangeAsync(candidates, "status IN ('Held', 'Confirmed')", now, actorId, ct);
        foreach (var change in changes)
        {
            audit.Add(ResourceAuditActions.AllocationReleased, ResourceAuditActions.AllocationEntity, change.Id.ToString(), actorId,
                new { from = change.PreviousStatus.ToString(), to = nameof(BookingStatus.Released), reason, change.EquipmentId, change.EventId });
            Outbox.Add(db, OutboxTypes.AllocationReleased, Payload(change, reason), now);
        }

        return changes;
    }

    internal static object Payload(AllocationChange change, string? reason) => new
    {
        allocationId = change.Id, change.EquipmentId, change.EventId, change.Quantity, from = change.From, to = change.To, reason,
    };

    /// <summary>Locks the items' rows (ascending, one statement), then releases the rows that still match <paramref name="condition"/> (@p1 = now).</summary>
    private async Task<List<AllocationChange>> ChangeAsync(
        IReadOnlyList<Candidate> candidates, string condition, DateTime now, Guid? actorId, CancellationToken ct)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        await LockOrder.LockEquipmentAsync(db, candidates.Select(c => c.EquipmentId), ct, includeDeleted: true);
        return await RawSql.QueryAsync(db,
            $"""
             UPDATE resource_allocations r
                SET status = 'Released', updated_at = @p1, updated_by = @p2::uuid
               FROM (SELECT id, status AS previous FROM resource_allocations WHERE id = ANY(@p0) ORDER BY id FOR UPDATE) o
              WHERE r.id = o.id AND r.{condition}
             RETURNING r.id, r.equipment_id, r.event_id, r.quantity, lower(r.during), upper(r.during), o.previous
             """,
            [candidates.Select(c => c.Id).ToArray(), now, actorId],
            r => new AllocationChange(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetInt32(3), VenueConflicts.Utc(r.GetDateTime(4)),
                VenueConflicts.Utc(r.GetDateTime(5)), Enum.Parse<BookingStatus>(r.GetString(6))), ct);
    }
}
