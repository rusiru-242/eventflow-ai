using EventFlow.Domain.Common;
using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Infrastructure.Resources;

/// <summary>An equipment row with its capacity (DATABASE_DESIGN.md §5.2).</summary>
public sealed record StockRow(
    Guid Id, string Name, string Sku, bool IsSerialized, bool IsActive, int TotalQuantity, int Capacity, decimal DailyRate, string Currency);

/// <summary>An allocation that uses stock now: Confirmed, or Held with an unexpired hold.</summary>
public sealed record ActiveAllocation(
    Guid Id, Guid EquipmentId, Guid EventId, string EventTitle, int Quantity, DateTime From, DateTime To, BookingStatus Status);

/// <summary>
/// Stock reads shared by the catalogue, availability, allocations and the shortage report. Capacity is
/// <c>total_quantity</c> for non-serialized items and the count of units that are Available or InUse for serialized
/// ones. <b>Demand</b> counts Confirmed allocations and Held ones whose hold has not expired. Callers that decide on the
/// result hold the equipment row lock (<see cref="LockOrder"/>) and read after taking it.
/// </summary>
public sealed class EquipmentStock(EventFlowDbContext db)
{
    private const string ActiveCondition = "(a.status = 'Confirmed' OR (a.status = 'Held' AND a.hold_expires_at > @p3))";

    public async Task<Dictionary<Guid, StockRow>> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        (await RawSql.QueryAsync(db,
            """
            SELECT e.id, e.name, e.sku, e.is_serialized, e.is_active, e.total_quantity, e.daily_rate, e.currency,
                   CASE WHEN e.is_serialized
                        THEN (SELECT count(*)::int FROM equipment_units u WHERE u.equipment_id = e.id AND u.status IN ('Available', 'InUse'))
                        ELSE e.total_quantity END
              FROM equipment e
             WHERE e.id = ANY(@p0) AND e.deleted_at IS NULL
            """,
            [ids.ToArray()],
            r => new StockRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), r.GetInt32(5),
                r.GetInt32(8), r.GetDecimal(6), r.GetString(7)), ct))
        .ToDictionary(s => s.Id);

    /// <summary>
    /// The exact peak demand per item over <c>[from, to)</c>, computed in SQL by the sweep of <see cref="PeakDemand"/>:
    /// each overlapping allocation, clipped to the window, contributes +quantity at its start and −quantity at its end;
    /// deltas are summed per instant (so touching windows do not overlap) and the running total's maximum is the peak.
    /// Uses the GiST index on <c>(equipment_id, during)</c>. Items without demand are missing (peak 0).
    /// </summary>
    public async Task<Dictionary<Guid, int>> PeakAsync(IReadOnlyCollection<Guid> ids, DateTime from, DateTime to, DateTime now, CancellationToken ct) =>
        (await RawSql.QueryAsync(db,
            $"""
             WITH a AS (
                 SELECT a.equipment_id, greatest(lower(a.during), @p1) AS s, least(upper(a.during), @p2) AS e, a.quantity
                   FROM resource_allocations a
                  WHERE a.equipment_id = ANY(@p0) AND a.during && tstzrange(@p1, @p2, '[)') AND {ActiveCondition}
             ), deltas AS (
                 SELECT equipment_id, t, sum(delta) AS delta
                   FROM (SELECT equipment_id, s AS t, quantity AS delta FROM a
                         UNION ALL
                         SELECT equipment_id, e AS t, -quantity AS delta FROM a) d
                  GROUP BY equipment_id, t
             ), levels AS (
                 SELECT equipment_id, sum(delta) OVER (PARTITION BY equipment_id ORDER BY t) AS level FROM deltas
             )
             SELECT equipment_id, max(level)::int FROM levels GROUP BY equipment_id
             """,
            [ids.ToArray(), from, to, now],
            r => (Id: r.GetGuid(0), Peak: r.GetInt32(1)), ct))
        .ToDictionary(x => x.Id, x => x.Peak);

    /// <summary>Active allocations overlapping <c>[from, to)</c>, of the given items or (null) of every live item.</summary>
    public async Task<List<ActiveAllocation>> ActiveAsync(IReadOnlyCollection<Guid>? ids, DateTime from, DateTime to, DateTime now, CancellationToken ct) =>
        await RawSql.QueryAsync(db,
            $"""
             SELECT a.id, a.equipment_id, a.event_id, ev.title, a.quantity, lower(a.during), upper(a.during), a.status
               FROM resource_allocations a
               JOIN events ev ON ev.id = a.event_id
               JOIN equipment e ON e.id = a.equipment_id AND e.deleted_at IS NULL
              WHERE (@p0::uuid[] IS NULL OR a.equipment_id = ANY(@p0)) AND a.during && tstzrange(@p1, @p2, '[)') AND {ActiveCondition}
              ORDER BY lower(a.during), a.id
             """,
            [ids?.ToArray(), from, to, now],
            r => new ActiveAllocation(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3), r.GetInt32(4),
                VenueConflicts.Utc(r.GetDateTime(5)), VenueConflicts.Utc(r.GetDateTime(6)), Enum.Parse<BookingStatus>(r.GetString(7))), ct);

    /// <summary>Shortage segments per item (only items that have one), with the allocations behind each segment.</summary>
    public async Task<List<EquipmentShortage>> ShortagesAsync(IReadOnlyCollection<Guid>? ids, DateTime from, DateTime to, DateTime now, CancellationToken ct)
    {
        var active = await ActiveAsync(ids, from, to, now, ct);
        if (active.Count == 0)
        {
            return [];
        }

        var stock = await ReadAsync(active.Select(a => a.EquipmentId).Distinct().ToList(), ct);
        var result = new List<EquipmentShortage>();
        foreach (var group in active.GroupBy(a => a.EquipmentId))
        {
            if (!stock.TryGetValue(group.Key, out var item))
            {
                continue;
            }

            var byId = group.ToDictionary(a => a.Id);
            var segments = PeakDemand.Shortages(group.Select(a => new DemandInterval(a.From, a.To, a.Quantity, a.Id)).ToList(), item.Capacity, from, to)
                .Select(s => new ShortageSegmentResponse(s.From, s.To, s.Capacity, s.Demand, s.Shortfall,
                    s.AllocationIds.Select(id => byId[id])
                        .Select(a => new AffectedAllocation(a.Id, a.EventId, a.EventTitle, a.Quantity, a.Status, a.From, a.To)).ToList()))
                .ToList();
            if (segments.Count > 0)
            {
                result.Add(new EquipmentShortage(item.Id, item.Name, item.Sku, item.Capacity, segments));
            }
        }

        return result.OrderBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.EquipmentId).ToList();
    }

    /// <summary>Shortage segments of one item from <paramref name="now"/> until its last active allocation ends.</summary>
    public async Task<IReadOnlyList<ShortageSegmentResponse>> FutureAsync(Guid equipmentId, DateTime now, CancellationToken ct)
    {
        var last = await RawSql.QueryAsync(db,
            $"""
             SELECT max(upper(a.during)) FROM resource_allocations a
              WHERE a.equipment_id = @p0 AND upper(a.during) > @p1 AND {ActiveCondition.Replace("@p3", "@p1", StringComparison.Ordinal)}
             """, [equipmentId, now], r => r.IsDBNull(0) ? (DateTime?)null : VenueConflicts.Utc(r.GetDateTime(0)), ct);
        if (last is not [{ } until])
        {
            return [];
        }

        var shortages = await ShortagesAsync([equipmentId], now, until, now, ct);
        return shortages.SelectMany(s => s.Segments).ToList();
    }

    /// <summary>
    /// Writes <c>resource.shortage_detected</c> in the caller's transaction when a change (stock adjustment, loss,
    /// damage, a unit sent to Maintenance or retired) created or worsened a shortage. <paramref name="before"/> is <see cref="FutureAsync"/> read under the
    /// same row lock before the change.
    /// </summary>
    public async Task NotifyIfWorseAsync(
        Guid equipmentId, IReadOnlyList<ShortageSegmentResponse> before, DateTime now, CancellationToken ct)
    {
        var earlier = before.Select(s => (s.From, s.To, s.Shortfall)).ToList();
        var worse = (await FutureAsync(equipmentId, now, ct))
            .Where(s => PeakDemand.IsWorse(s.From, s.To, s.Shortfall, earlier))
            .ToList();
        if (worse.Count == 0)
        {
            return;
        }

        Outbox.Add(db, OutboxTypes.ResourceShortageDetected, new
        {
            equipmentId,
            shortfall = worse.Max(s => s.Shortfall),
            from = worse.Min(s => s.From),
            to = worse.Max(s => s.To),
            eventIds = worse.SelectMany(s => s.Allocations).Select(a => a.EventId).Distinct().ToArray(),
        }, now);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>For serialized items: total_quantity = the count of units that are not Retired. Run under the equipment row lock.</summary>
    public async Task RecomputeSerializedTotalAsync(Guid equipmentId, DateTime now, Guid? actorId, CancellationToken ct) =>
        await RawSql.QueryAsync(db,
            """
            UPDATE equipment
               SET total_quantity = (SELECT count(*)::int FROM equipment_units u WHERE u.equipment_id = @p0 AND u.status <> 'Retired'),
                   updated_at = @p1, updated_by = @p2::uuid
             WHERE id = @p0
            RETURNING total_quantity
            """,
            [equipmentId, now, actorId], r => r.GetInt32(0), ct);
}
