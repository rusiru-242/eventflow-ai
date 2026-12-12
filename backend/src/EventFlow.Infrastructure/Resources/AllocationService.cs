using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Resources;

/// <summary>
/// Equipment allocations (DATABASE_DESIGN.md §5.2), the same lifecycle as venue reservations: Held (with an expiry)
/// → Confirmed by a resource manager, or → Released (expiry, release, event cancelled or deleted).
/// <para>
/// <b>Stock</b> is enforced here, not by a constraint: under the equipment row lock, an item fits when the requested
/// quantity plus the <b>exact peak</b> of the overlapping Confirmed and unexpired Held allocations is at most its
/// capacity (<see cref="EquipmentStock.PeakAsync"/>). The lock is held until commit, so two requests for the same
/// item cannot both pass the check. A request for several items locks all their rows in one statement, in ascending
/// id order, and is all-or-nothing.
/// </para>
/// <para><b>Lock order</b> (<see cref="LockOrder"/>): event row, the venues of the event's active reservation, equipment rows, allocation rows.</para>
/// </summary>
public sealed class AllocationService(
    EventFlowDbContext db, EventAccess events, EquipmentStock stock, AllocationLedger ledger, AuditWriter audit,
    ICurrentUserAccessor currentUser, IOptions<ResourceOptions> options, TimeProvider timeProvider)
{
    public const int MaxItems = 50;
    private const int ExpiredBatch = 1000;

    public async Task<AllocationSetResponse> CreateAsync(
        Guid eventId, IReadOnlyList<AllocationItemCommand> items, DateTime from, DateTime to, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (VenueWindows.Validate(from, to, VenueWindows.MaxReservation, notBefore: now) is { } error)
        {
            throw ProblemException.Validation("from", error);
        }

        if (items.Count is 0 or > MaxItems || items.Select(i => i.EquipmentId).Distinct().Count() != items.Count)
        {
            throw ProblemException.Validation("items", $"List 1 to {MaxItems} different equipment items.");
        }

        // Ownership first: other organizers get 404 before anything about the equipment is revealed.
        await events.ForUpdateAsync(eventId, ct);
        var actorId = UserId;
        var ids = items.Select(i => i.EquipmentId).ToList();

        return await db.InTransactionAsync(async c =>
        {
            // 1. The event row.
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, c)
                     ?? throw ProblemException.NotFound("The event does not exist.");
            if (!ReservationService.ReservableStatuses.Contains(ev.Status))
            {
                throw ProblemException.Conflict(ProblemTypes.EventNotReservable,
                    $"Equipment can only be allocated while the event is Draft, ChangesRequested, UnderReview or Approved; it is {ev.Status}.",
                    new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
            }

            if (ev.StartsAt is { } startsAt && ev.EndsAt is { } endsAt && !VenueWindows.Covers(from, to, startsAt, endsAt))
            {
                throw new ProblemException(422, ProblemTypes.WindowDoesNotCoverEvent, "The allocation must cover the event's start and end.",
                    new Dictionary<string, object?> { ["eventStartsAt"] = startsAt, ["eventEndsAt"] = endsAt });
            }

            // 2. The venues of the event's active reservation, so it cannot be released or moved while we check against it.
            var venues = await RawSql.QueryAsync(db,
                """
                SELECT DISTINCT venue_id FROM venue_reservations
                 WHERE event_id = @p0 AND (status = 'Confirmed' OR (status = 'Held' AND hold_expires_at > @p1))
                """, [eventId, now], r => r.GetGuid(0), c);
            await LockOrder.LockVenuesAsync(db, venues, c);
            var reservation = await db.VenueReservations.AsNoTracking()
                .Where(r => r.EventId == eventId && (r.Status == BookingStatus.Confirmed || (r.Status == BookingStatus.Held && r.HoldExpiresAt > now)))
                .Select(r => (TimeWindow?)r.During).FirstOrDefaultAsync(c);
            if (reservation is { } held && (from < held.Start || to > held.End))
            {
                throw new ProblemException(422, ProblemTypes.WindowOutsideReservation,
                    "The allocation must lie within the event's venue reservation.",
                    new Dictionary<string, object?> { ["reservationFrom"] = held.Start, ["reservationTo"] = held.End });
            }

            // 3. Every requested equipment row, ascending, in one statement.
            var locked = await LockOrder.LockEquipmentAsync(db, ids, c);
            var missing = ids.Except(locked).ToList();
            if (missing.Count > 0)
            {
                throw new ProblemException(404, ProblemTypes.NotFound, "An equipment item does not exist.",
                    new Dictionary<string, object?> { ["equipmentIds"] = missing });
            }

            await ledger.ReleaseExpiredAsync(ids, now, ExpiredBatch, null, c);
            var rows = await stock.ReadAsync(ids, c);
            var inactive = ids.Where(id => !rows[id].IsActive).ToList();
            if (inactive.Count > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.EquipmentInactive, "An equipment item is not available for allocation.",
                    new Dictionary<string, object?> { ["equipmentIds"] = inactive });
            }

            var peaks = await stock.PeakAsync(ids, from, to, now, c);
            var checks = items.Select(i => Check(rows[i.EquipmentId], i.Quantity, peaks.GetValueOrDefault(i.EquipmentId))).ToList();
            if (checks.Any(x => !x.Fits))
            {
                throw ProblemException.Conflict(ProblemTypes.InsufficientStock, "Not enough stock for every item in this window.",
                    new Dictionary<string, object?> { ["items"] = checks });
            }

            // 4. The new rows: all or nothing.
            var created = new List<ResourceAllocation>();
            foreach (var item in items)
            {
                var allocation = new ResourceAllocation
                {
                    EquipmentId = item.EquipmentId, EventId = eventId, Quantity = item.Quantity, During = new TimeWindow(from, to),
                    Status = BookingStatus.Held, HoldExpiresAt = now + options.Value.HoldDuration,
                };
                db.ResourceAllocations.Add(allocation);
                created.Add(allocation);
                audit.Add(ResourceAuditActions.AllocationHeld, ResourceAuditActions.AllocationEntity, allocation.Id.ToString(), actorId,
                    new { from = (string?)null, to = nameof(BookingStatus.Held), item.EquipmentId, eventId, item.Quantity, holdExpiresAt = allocation.HoldExpiresAt });
                Outbox.Add(db, OutboxTypes.AllocationHeld, Payload(allocation), now);
            }

            await db.SaveChangesAsync(c);
            var responses = await ToResponsesAsync(created, c);
            return new AllocationSetResponse(responses, Money.Format(responses.Sum(r => decimal.Parse(r.Cost.Amount, System.Globalization.CultureInfo.InvariantCulture))),
                rows[ids[0]].Currency);
        }, ct);
    }

    /// <summary>Held → Confirmed with one conditional UPDATE, only while the hold has not expired (allocations.confirm).</summary>
    public async Task<AllocationResponse> ConfirmAsync(Guid id, CancellationToken ct)
    {
        var allocation = await LoadAsync(id, ct);
        var userId = UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [allocation.EquipmentId], c, includeDeleted: true);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var confirmed = await db.Database.ExecuteSqlAsync(
                $"""
                 UPDATE resource_allocations
                    SET status = 'Confirmed', confirmed_by = {userId}, confirmed_at = {now}, updated_at = {now}, updated_by = {userId}
                  WHERE id = {id} AND status = 'Held' AND hold_expires_at > {now}
                 """, c);
            var current = await db.ResourceAllocations.AsNoTracking().FirstAsync(a => a.Id == id, c);
            if (confirmed != 1)
            {
                throw current.Status == BookingStatus.Held
                    ? ProblemException.Conflict(ProblemTypes.HoldExpired, "The hold has expired and can no longer be confirmed.",
                        new Dictionary<string, object?> { ["holdExpiresAt"] = current.HoldExpiresAt })
                    : InvalidState(current.Status, "Only held allocations can be confirmed.");
            }

            audit.Add(ResourceAuditActions.AllocationConfirmed, ResourceAuditActions.AllocationEntity, id.ToString(), userId,
                new { from = nameof(BookingStatus.Held), to = nameof(BookingStatus.Confirmed), current.EquipmentId, current.EventId });
            Outbox.Add(db, OutboxTypes.AllocationConfirmed, Payload(current), now);
            await db.SaveChangesAsync(c);
            return (await ToResponsesAsync([current], c))[0];
        }, ct);
    }

    /// <summary>
    /// Held/Confirmed → Released by the event's organizer (events.update_own), events.update_any or allocations.confirm;
    /// anyone else gets 404. 409 equipment-outstanding while checked-out equipment has not come back.
    /// </summary>
    public async Task<AllocationResponse> ReleaseAsync(Guid id, string? reason, CancellationToken ct)
    {
        var allocation = await LoadAsync(id, ct);
        var organizerId = await db.Events.IgnoreQueryFilters().Where(e => e.Id == allocation.EventId).Select(e => e.OrganizerId).FirstAsync(ct);
        var userId = UserId;
        var allowed = (organizerId == userId && Has(Permissions.Events.UpdateOwn)) || Has(Permissions.Events.UpdateAny)
                      || Has(Permissions.Allocations.Confirm);
        if (!allowed)
        {
            throw ProblemException.NotFound("The allocation does not exist.");
        }

        var note = VenueService.Normalize(reason);
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [allocation.EquipmentId], c, includeDeleted: true);
            var current = await db.ResourceAllocations.FirstAsync(a => a.Id == id, c);
            if (current.Status is not (BookingStatus.Held or BookingStatus.Confirmed))
            {
                throw InvalidState(current.Status, "Only held or confirmed allocations can be released.");
            }

            var outstanding = (await MovementService.TallyAsync(db, id, c)).Outstanding;
            if (outstanding > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.EquipmentOutstanding,
                    "Equipment of this allocation is still checked out. Record its return, damage or loss first.",
                    new Dictionary<string, object?> { ["outstanding"] = outstanding });
            }

            var previous = current.Status;
            var now = timeProvider.GetUtcNow().UtcDateTime;
            current.Status = BookingStatus.Released;
            audit.Add(ResourceAuditActions.AllocationReleased, ResourceAuditActions.AllocationEntity, id.ToString(), userId,
                new { from = previous.ToString(), to = nameof(BookingStatus.Released), reason = note, current.EquipmentId, current.EventId });
            Outbox.Add(db, OutboxTypes.AllocationReleased, Payload(current, note), now);
            await db.SaveChangesAsync(c);
            return (await ToResponsesAsync([current], c))[0];
        }, ct);
    }

    /// <summary>Moves an unexpired hold's expiry later, up to created_at + Resources:MaxHoldDuration (allocations.confirm).</summary>
    public async Task<AllocationResponse> ExtendHoldAsync(Guid id, DateTime until, CancellationToken ct)
    {
        var allocation = await LoadAsync(id, ct);
        var userId = UserId;
        return await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEquipmentAsync(db, [allocation.EquipmentId], c, includeDeleted: true);
            var current = await db.ResourceAllocations.FirstAsync(a => a.Id == id, c);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (current.Status != BookingStatus.Held)
            {
                throw InvalidState(current.Status, "Only held allocations can be extended.");
            }

            if (current.HoldExpiresAt is not { } expires || expires <= now)
            {
                throw ProblemException.Conflict(ProblemTypes.HoldExpired, "The hold has expired.",
                    new Dictionary<string, object?> { ["holdExpiresAt"] = current.HoldExpiresAt });
            }

            if (until <= expires)
            {
                throw ProblemException.Validation("holdExpiresAt", "The new expiry must be later than the current one.");
            }

            var limit = current.CreatedAt + options.Value.MaxHoldDuration;
            if (until > limit)
            {
                throw new ProblemException(422, ProblemTypes.HoldExtensionLimit, "The hold cannot be extended that far.",
                    new Dictionary<string, object?> { ["maxHoldExpiresAt"] = limit });
            }

            current.HoldExpiresAt = until;
            audit.Add(ResourceAuditActions.HoldExtended, ResourceAuditActions.AllocationEntity, id.ToString(), userId,
                new { previousHoldExpiresAt = expires, holdExpiresAt = until });
            await db.SaveChangesAsync(c);
            return (await ToResponsesAsync([current], c))[0];
        }, ct);
    }

    /// <summary>An event's allocations, newest first: its organizer (events.read_own), events.read_any or allocations.read_any; else 404.</summary>
    public async Task<IReadOnlyList<AllocationResponse>> ListForEventAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct)
                 ?? throw ProblemException.NotFound("The event does not exist.");
        var allowed = (ev.OrganizerId == currentUser.UserId && Has(Permissions.Events.ReadOwn)) || Has(Permissions.Events.ReadAny)
                      || Has(Permissions.Allocations.ReadAny);
        if (!allowed)
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        var rows = await db.ResourceAllocations.AsNoTracking().Where(a => a.EventId == eventId)
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);
        return await ToResponsesAsync(rows, ct);
    }

    /// <summary>The allocations calendar (allocations.read_any), ordered by time, with event, organizer and item names.</summary>
    public async Task<PagedResponse<AllocationCalendarItem>> ListAsync(AllocationListQuery filter, PageRequest page, CancellationToken ct)
    {
        IQueryable<ResourceAllocation> query;
        if (filter.From is { } from && filter.To is { } to)
        {
            if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
            {
                throw ProblemException.Validation("to", error);
            }

            query = db.ResourceAllocations.FromSql(
                $"SELECT a.*, a.xmin FROM resource_allocations a WHERE a.during && tstzrange({from}, {to}, '[)')");
        }
        else if (filter.From is not null || filter.To is not null)
        {
            throw ProblemException.Validation("from", "Give both from and to, or neither.");
        }
        else
        {
            query = db.ResourceAllocations;
        }

        query = query.AsNoTracking();
        if (filter.EquipmentId is { } equipmentId)
        {
            query = query.Where(a => a.EquipmentId == equipmentId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(a => a.Status == status);
        }

        var total = await query.CountAsync(ct);
        var rows = await (
                from a in query
                join e in db.Events.IgnoreQueryFilters() on a.EventId equals e.Id
                join q in db.Equipment.IgnoreQueryFilters() on a.EquipmentId equals q.Id
                orderby a.During, a.Id
                select new { a, e.Title, e.OrganizerId, q.Name })
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);

        var organizerIds = rows.Select(x => x.OrganizerId).Distinct().ToList();
        var names = await db.UserProfiles.AsNoTracking().Where(p => organizerIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.FirstName + " " + p.LastName, ct);
        var items = rows.Select(x => new AllocationCalendarItem(
            x.a.Id, x.a.EquipmentId, x.Name, x.a.EventId, x.Title, x.OrganizerId, names.GetValueOrDefault(x.OrganizerId), x.a.Quantity,
            x.a.During.Start, x.a.During.End, x.a.Status, x.a.HoldExpiresAt, x.a.ConfirmedAt)).ToList();
        return PagedResponse<AllocationCalendarItem>.Create(items, page, total);
    }

    internal static ItemAvailability Check(StockRow row, int requested, int peak)
    {
        var available = Math.Max(0, row.Capacity - peak);
        return new ItemAvailability(row.Id, row.Name, requested, row.Capacity, peak, available, requested <= row.Capacity - peak);
    }

    /// <summary>Responses with item names and cost estimates (the event's time zone decides the days).</summary>
    internal async Task<IReadOnlyList<AllocationResponse>> ToResponsesAsync(IReadOnlyList<ResourceAllocation> allocations, CancellationToken ct)
    {
        var equipmentIds = allocations.Select(a => a.EquipmentId).Distinct().ToList();
        var eventIds = allocations.Select(a => a.EventId).Distinct().ToList();
        var equipment = await db.Equipment.IgnoreQueryFilters().AsNoTracking().Where(e => equipmentIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);
        var zones = await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => eventIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.TimeZone, ct);
        return allocations.Select(a =>
        {
            var item = equipment[a.EquipmentId];
            var cost = EquipmentCost.Estimate(item.DailyRate, a.Quantity, a.During.Start, a.During.End, Zone(zones[a.EventId]));
            return new AllocationResponse(a.Id, a.EventId, a.EquipmentId, item.Name, item.Sku, a.Quantity, a.During.Start, a.During.End,
                a.Status, a.HoldExpiresAt, a.ConfirmedAt, a.ConfirmedBy,
                new CostEstimate(Money.Format(cost.Amount), item.Currency, Money.Format(item.DailyRate), cost.Days, a.Quantity),
                a.CreatedAt, a.UpdatedAt);
        }).ToList();
    }

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    private async Task<ResourceAllocation> LoadAsync(Guid id, CancellationToken ct) =>
        await db.ResourceAllocations.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct)
        ?? throw ProblemException.NotFound("The allocation does not exist.");

    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    private bool Has(string permission) => currentUser.HasPermission(permission);

    internal static ProblemException InvalidState(BookingStatus status, string title) =>
        ProblemException.Conflict(ProblemTypes.InvalidState, title,
            new Dictionary<string, object?> { ["allocationStatus"] = status.ToString() });

    private static object Payload(ResourceAllocation a, string? reason = null) => new
    {
        allocationId = a.Id, a.EquipmentId, a.EventId, a.Quantity, from = a.During.Start, to = a.During.End, reason,
    };
}
