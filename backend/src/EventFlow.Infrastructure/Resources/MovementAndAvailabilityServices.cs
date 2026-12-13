using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Resources;

/// <summary>
/// The movement ledger of an allocation (<c>resource_movements</c>, append-only by trigger): check-out, return, damage
/// and loss, checked by <see cref="MovementRules"/>. Every movement runs under the equipment row lock, then the
/// allocation row lock (<see cref="LockOrder"/>), so unit status, <c>total_quantity</c> and the ledger change together.
/// Check-outs need a Confirmed allocation; returns, damage and loss are accepted while units are out, even after the
/// allocation was released (an event cancelled while equipment was out must still get it back).
/// </summary>
public sealed class MovementService(
    EventFlowDbContext db, EquipmentStock stock, AuditWriter audit, ICurrentUserAccessor currentUser, TimeProvider timeProvider)
{
    public async Task<RecordedMovementResponse> RecordAsync(Guid allocationId, MovementCommand command, CancellationToken ct)
    {
        var allocation = await db.ResourceAllocations.AsNoTracking().FirstOrDefaultAsync(a => a.Id == allocationId, ct)
                         ?? throw ProblemException.NotFound("The allocation does not exist.");
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        if (command.Quantity <= 0)
        {
            throw ProblemException.Validation("quantity", "quantity must be at least 1.");
        }

        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [allocation.EquipmentId], c, includeDeleted: true);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM resource_allocations WHERE id = {allocationId} FOR UPDATE", c);
            var current = await db.ResourceAllocations.AsNoTracking().FirstAsync(a => a.Id == allocationId, c);
            var equipment = await db.Equipment.IgnoreQueryFilters().AsNoTracking().FirstAsync(e => e.Id == current.EquipmentId, c);
            if (command.Type == MovementType.CheckOut && current.Status != BookingStatus.Confirmed)
            {
                throw AllocationService.InvalidState(current.Status, "Equipment can only be checked out for confirmed allocations.");
            }

            var tally = await TallyAsync(db, allocationId, c);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            EquipmentUnit? unit = null;
            if (equipment.IsSerialized)
            {
                if (command.EquipmentUnitId is not { } unitId || command.Quantity != 1)
                {
                    throw ProblemException.Validation("equipmentUnitId", "Serialized equipment moves one unit at a time: give equipmentUnitId and quantity 1.");
                }

                unit = await db.EquipmentUnits.FirstOrDefaultAsync(u => u.Id == unitId && u.EquipmentId == equipment.Id, c)
                       ?? throw ProblemException.NotFound("The unit does not exist for this equipment item.");
                if (command.Type == MovementType.CheckOut)
                {
                    if (unit.Status != EquipmentUnitStatus.Available)
                    {
                        throw ProblemException.Conflict(ProblemTypes.UnitNotAvailable, "The unit is not available for check-out.",
                            new Dictionary<string, object?> { ["unitStatus"] = unit.Status.ToString() });
                    }
                }
                else if (await UnitOutstandingAsync(allocationId, unitId, c) <= 0 || unit.Status != EquipmentUnitStatus.InUse)
                {
                    throw ProblemException.Conflict(ProblemTypes.UnitNotCheckedOut, "The unit is not checked out on this allocation.",
                        new Dictionary<string, object?> { ["unitStatus"] = unit.Status.ToString() });
                }
            }
            else if (command.EquipmentUnitId is not null)
            {
                throw ProblemException.Validation("equipmentUnitId", "This item is not serialized: give a quantity without a unit.");
            }

            switch (MovementRules.Check(command.Type, command.Quantity, current.Quantity, tally))
            {
                case MovementError.ExceedsAllocation:
                    throw ProblemException.Conflict(ProblemTypes.MovementExceedsAllocation,
                        "That would check out more than the allocation holds.",
                        new Dictionary<string, object?> { ["allocated"] = current.Quantity, ["outstanding"] = tally.Outstanding });
                case MovementError.NotCheckedOut:
                    throw ProblemException.Conflict(ProblemTypes.MovementExceedsAllocation,
                        "That is more than is checked out on this allocation.",
                        new Dictionary<string, object?> { ["allocated"] = current.Quantity, ["outstanding"] = tally.Outstanding });
            }

            var shortBefore = command.Type is MovementType.Lost or MovementType.Damaged ? await stock.FutureAsync(equipment.Id, now, c) : [];
            var movement = new ResourceMovement
            {
                AllocationId = allocationId, EquipmentUnitId = unit?.Id, Type = command.Type, Quantity = command.Quantity, OccurredAt = now,
                PerformedBy = userId, Notes = Venues.VenueService.Normalize(command.Notes),
            };
            db.ResourceMovements.Add(movement);
            if (unit is not null)
            {
                unit.Status = MovementRules.UnitAfter(command.Type, unit.Status)!.Value;
            }

            audit.Add(ResourceAuditActions.MovementRecorded, ResourceAuditActions.AllocationEntity, allocationId.ToString(), userId,
                new { movementId = movement.Id, type = command.Type.ToString(), command.Quantity, equipmentUnitId = unit?.Id, unitStatus = unit?.Status.ToString() });
            await db.SaveChangesAsync(c);

            // A damaged unit goes to Maintenance: it stays in total_quantity (only Retired units leave it) but no longer
            // counts towards capacity. A loss retires the unit, or reduces a non-serialized item's stock.
            if (command.Type == MovementType.Lost)
            {
                if (equipment.IsSerialized)
                {
                    await stock.RecomputeSerializedTotalAsync(equipment.Id, now, userId, c);
                }
                else
                {
                    await db.Database.ExecuteSqlAsync(
                        $"UPDATE equipment SET total_quantity = greatest(total_quantity - {command.Quantity}, 0), updated_at = {now}, updated_by = {userId} WHERE id = {equipment.Id}", c);
                }

            }

            if (command.Type is MovementType.Lost or MovementType.Damaged)
            {
                await stock.NotifyIfWorseAsync(equipment.Id, shortBefore, now, c);
            }

            var summary = Summary(current.Quantity, tally.With(command.Type, command.Quantity));
            return new RecordedMovementResponse(ToResponse(movement, unit?.SerialNumber), summary);
        }, ct);
    }

    public async Task<MovementListResponse> ListAsync(Guid allocationId, CancellationToken ct)
    {
        var allocation = await db.ResourceAllocations.AsNoTracking().FirstOrDefaultAsync(a => a.Id == allocationId, ct)
                         ?? throw ProblemException.NotFound("The allocation does not exist.");
        var rows = await (
                from m in db.ResourceMovements.AsNoTracking()
                where m.AllocationId == allocationId
                join u in db.EquipmentUnits on m.EquipmentUnitId equals u.Id into units
                from u in units.DefaultIfEmpty()
                orderby m.OccurredAt, m.Id
                select new { m, Serial = u == null ? null : u.SerialNumber })
            .ToListAsync(ct);
        var tally = await TallyAsync(db, allocationId, ct);
        return new MovementListResponse(allocationId, Summary(allocation.Quantity, tally), rows.Select(r => ToResponse(r.m, r.Serial)).ToList());
    }

    /// <summary>Sums of the allocation's movements by type.</summary>
    internal static async Task<MovementTally> TallyAsync(EventFlowDbContext db, Guid allocationId, CancellationToken ct)
    {
        var sums = await db.ResourceMovements.AsNoTracking().Where(m => m.AllocationId == allocationId)
            .GroupBy(m => m.Type).Select(g => new { g.Key, Sum = g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        return new MovementTally(sums.GetValueOrDefault(MovementType.CheckOut), sums.GetValueOrDefault(MovementType.Return),
            sums.GetValueOrDefault(MovementType.Damaged), sums.GetValueOrDefault(MovementType.Lost));
    }

    private async Task<int> UnitOutstandingAsync(Guid allocationId, Guid unitId, CancellationToken ct) =>
        await db.ResourceMovements.AsNoTracking().Where(m => m.AllocationId == allocationId && m.EquipmentUnitId == unitId)
            .SumAsync(m => m.Type == MovementType.CheckOut ? 1 : -1, ct);

    private static MovementSummary Summary(int allocated, MovementTally t) =>
        new(allocated, t.CheckedOut, t.Returned, t.Damaged, t.Lost, t.Outstanding);

    private static MovementResponse ToResponse(ResourceMovement m, string? serialNumber) =>
        new(m.Id, m.AllocationId, m.Type, m.Quantity, m.EquipmentUnitId, serialNumber, m.OccurredAt, m.PerformedBy, m.Notes);
}

/// <summary>
/// Equipment availability for a window (at most 92 days): capacity, the exact peak demand (SQL sweep), what is left,
/// whether a quantity fits, and the demand profile. Event ids and titles only for allocations.read_any.
/// </summary>
public sealed class EquipmentAvailabilityService(EquipmentStock stock, ICurrentUserAccessor currentUser, TimeProvider timeProvider)
{
    public async Task<EquipmentAvailabilityResponse> GetAsync(Guid id, DateTime from, DateTime to, int requested, CancellationToken ct)
    {
        Validate(from, to);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = (await stock.ReadAsync([id], ct)).GetValueOrDefault(id) ?? throw ProblemException.NotFound("The equipment item does not exist.");
        var peak = (await stock.PeakAsync([id], from, to, now, ct)).GetValueOrDefault(id);
        var active = await stock.ActiveAsync([id], from, to, now, ct);
        var detailed = currentUser.HasPermission(Permissions.Allocations.ReadAny);
        var check = AllocationService.Check(row, requested, peak);
        var segments = PeakDemand.Profile(active.Select(a => new DemandInterval(a.From, a.To, a.Quantity)), from, to)
            .Select(s => new DemandSegmentResponse(s.From, s.To, s.Quantity)).ToList();
        var busy = active.Select(a => detailed
            ? new EquipmentBusyInterval(a.From, a.To, a.Quantity, a.Status, a.Id, a.EventId, a.EventTitle)
            : new EquipmentBusyInterval(a.From, a.To, a.Quantity, a.Status)).ToList();
        return new EquipmentAvailabilityResponse(id, from, to, row.Capacity, peak, check.Available, requested, check.Fits, detailed, segments, busy);
    }

    /// <summary>Checks several items at once (for planners and the resource agent). Unknown or deleted items are 404.</summary>
    public async Task<BatchAvailabilityResponse> CheckAsync(DateTime from, DateTime to, IReadOnlyList<AllocationItemCommand> items, CancellationToken ct)
    {
        Validate(from, to);
        var ids = items.Select(i => i.EquipmentId).ToList();
        var rows = await stock.ReadAsync(ids, ct);
        var missing = ids.Where(id => !rows.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            throw new ProblemException(404, ProblemTypes.NotFound, "An equipment item does not exist.",
                new Dictionary<string, object?> { ["equipmentIds"] = missing });
        }

        var peaks = await stock.PeakAsync(ids, from, to, timeProvider.GetUtcNow().UtcDateTime, ct);
        var checks = items.Select(i => AllocationService.Check(rows[i.EquipmentId], i.Quantity, peaks.GetValueOrDefault(i.EquipmentId))).ToList();
        return new BatchAvailabilityResponse(from, to, checks.All(x => x.Fits), checks);
    }

    private static void Validate(DateTime from, DateTime to)
    {
        if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }
    }
}

/// <summary>
/// The shortage report (allocations.read_any): per item, the segments of <c>[from, to)</c> (at most 92 days) where the
/// peak of Confirmed and unexpired Held allocations exceeds the item's current capacity, with the allocations involved.
/// </summary>
public sealed class ShortageService(EquipmentStock stock, TimeProvider timeProvider)
{
    public async Task<ShortageReport> ReportAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        return new ShortageReport(from, to, await stock.ShortagesAsync(null, from, to, timeProvider.GetUtcNow().UtcDateTime, ct));
    }
}
