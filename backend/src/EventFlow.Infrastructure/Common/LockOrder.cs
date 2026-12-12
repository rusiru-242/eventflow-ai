using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Common;

/// <summary>
/// The one global lock order for every write that touches events, venues and equipment (docs/SYSTEM_ARCHITECTURE.md
/// "Lock order"):
/// <list type="number">
/// <item>the <b>event row</b> (<c>SELECT … FOR UPDATE</c>);</item>
/// <item><b>venue advisory locks</b>, ascending venue id (<see cref="RawSql.LockVenueAsync"/>, the key the
/// block/reservation trigger also takes);</item>
/// <item><b>equipment rows</b> (<c>FOR UPDATE</c>), ascending id, all in one statement;</item>
/// <item>the rows being inserted or updated (reservations, allocations, units, movements).</item>
/// </list>
/// A writer may start lower in the list (the hold-expiry jobs start at venues or equipment) but never goes back up,
/// so no two writers can wait for each other in a cycle. Anything that changes <c>total_quantity</c> or a unit's
/// status takes the equipment row lock first. All of it runs at READ COMMITTED, so the statements after a lock see
/// what the previous lock holder committed.
/// </summary>
public static class LockOrder
{
    /// <summary>
    /// Distinct ids in PostgreSQL's uuid order (the 16 bytes compared in RFC 4122 order), so the order in C# is the
    /// order of <c>ORDER BY id</c> in SQL.
    /// </summary>
    public static IReadOnlyList<Guid> Ascending(IEnumerable<Guid> ids) =>
        ids.Distinct().Order(UuidComparer.Instance).ToList();

    /// <summary>Step 1: the event row, if it exists and is not deleted.</summary>
    internal static Task LockEventAsync(EventFlowDbContext db, Guid eventId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM events WHERE id = {eventId} AND deleted_at IS NULL FOR UPDATE", ct);

    /// <summary>Step 2: venue advisory locks in ascending order.</summary>
    internal static async Task LockVenuesAsync(EventFlowDbContext db, IEnumerable<Guid> venueIds, CancellationToken ct)
    {
        foreach (var id in Ascending(venueIds))
        {
            await RawSql.LockVenueAsync(db, id, ct);
        }
    }

    /// <summary>
    /// Step 3: the live equipment rows among <paramref name="equipmentIds"/>, locked in ascending id order by one
    /// statement (the sort runs below the row locking, so rows are locked in that order). Returns the ids it locked;
    /// unknown ids, and deleted ones unless <paramref name="includeDeleted"/>, are missing from the result.
    /// </summary>
    internal static async Task<IReadOnlyList<Guid>> LockEquipmentAsync(
        EventFlowDbContext db, IEnumerable<Guid> equipmentIds, CancellationToken ct, bool includeDeleted = false)
    {
        var ids = Ascending(equipmentIds).ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        return await RawSql.QueryAsync(db,
            includeDeleted
                ? "SELECT id FROM equipment WHERE id = ANY(@p0) ORDER BY id FOR UPDATE"
                : "SELECT id FROM equipment WHERE id = ANY(@p0) AND deleted_at IS NULL ORDER BY id FOR UPDATE",
            [ids], r => r.GetGuid(0), ct);
    }

    private sealed class UuidComparer : IComparer<Guid>
    {
        public static readonly UuidComparer Instance = new();

        public int Compare(Guid x, Guid y)
        {
            Span<byte> a = stackalloc byte[16];
            Span<byte> b = stackalloc byte[16];
            x.TryWriteBytes(a, bigEndian: true, out _);
            y.TryWriteBytes(b, bigEndian: true, out _);
            return a.SequenceCompareTo(b);
        }
    }
}
