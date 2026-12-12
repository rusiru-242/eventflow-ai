using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Venues;

/// <summary>
/// Venue reservations (DATABASE_DESIGN.md §5.1): Held (with an expiry) → Confirmed by a venue manager, or → Released
/// (expiry, organizer or manager release, event deleted), or → Cancelled (event cancelled).
/// <para>
/// <b>Isolation.</b> Every write here runs at PostgreSQL's default READ COMMITTED inside
/// <see cref="TransactionExtensions.InTransactionAsync{T}"/> (the retrying execution strategy needs explicit
/// transactions to run inside it). READ COMMITTED is required, not just allowed: the block/reservation trigger
/// serialises writers per venue with an advisory lock, and each statement then takes a fresh snapshot, so it sees what
/// the previous lock holder committed. Under REPEATABLE READ or SERIALIZABLE the snapshot would predate the lock and
/// the trigger could miss a just-committed block (§4.2). The exclusion constraint makes double-booking impossible either way.
/// </para>
/// <para><b>Lock order:</b> event row (FOR UPDATE), then venue advisory lock(s) in ascending id order, then reservation rows.</para>
/// </summary>
public sealed class ReservationService(
    EventFlowDbContext db, EventAccess events, VenueAccess venues, ReservationLedger ledger, AuditWriter audit,
    IOptions<VenueOptions> options, TimeProvider timeProvider)
{
    /// <summary>Events in these states may hold a venue (planning through approval).</summary>
    public static readonly IReadOnlySet<EventStatus> ReservableStatuses = new HashSet<EventStatus>
    {
        EventStatus.Draft, EventStatus.ChangesRequested, EventStatus.UnderReview, EventStatus.Approved,
    };

    private const int ExpiredBatch = 1000;

    public async Task<ReservationResponse> CreateAsync(Guid eventId, Guid venueId, DateTime from, DateTime to, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (VenueWindows.Validate(from, to, VenueWindows.MaxReservation, notBefore: now) is { } error)
        {
            throw ProblemException.Validation("from", error);
        }

        // Ownership first, so other organizers get 404 before anything about the venue is revealed.
        await events.ForUpdateAsync(eventId, ct);
        var actorId = venues.UserId;

        try
        {
            return await db.InTransactionAsync(async c =>
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM events WHERE id = {eventId} AND deleted_at IS NULL FOR UPDATE", c);
                var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, c)
                         ?? throw ProblemException.NotFound("The event does not exist.");
                if (!ReservableStatuses.Contains(ev.Status))
                {
                    throw ProblemException.Conflict(ProblemTypes.EventNotReservable,
                        $"A venue can only be reserved while the event is Draft, ChangesRequested, UnderReview or Approved; it is {ev.Status}.",
                        new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
                }

                // Lock the target venue and the venues of this event's expired holds, in ascending order.
                var expiredOfEvent = await RawSql.QueryAsync(db,
                    "SELECT DISTINCT venue_id FROM venue_reservations WHERE event_id = @p0 AND status = 'Held' AND hold_expires_at <= @p1",
                    [eventId, now], r => r.GetGuid(0), c);
                foreach (var id in expiredOfEvent.Append(venueId).Distinct().Order())
                {
                    await RawSql.LockVenueAsync(db, id, c);
                }

                var venue = await db.Venues.AsNoTracking().FirstOrDefaultAsync(v => v.Id == venueId, c)
                            ?? throw ProblemException.NotFound("The venue does not exist.");
                if (!venue.IsActive)
                {
                    throw ProblemException.Conflict(ProblemTypes.VenueInactive, "The venue is not accepting reservations.");
                }

                if (venue.Capacity < ev.ExpectedAttendance)
                {
                    throw ProblemException.Conflict(ProblemTypes.CapacityTooSmall,
                        "The venue is too small for the event's expected attendance.",
                        new Dictionary<string, object?> { ["capacity"] = venue.Capacity, ["expectedAttendance"] = ev.ExpectedAttendance });
                }

                if (ev.StartsAt is { } startsAt && ev.EndsAt is { } endsAt && !VenueWindows.Covers(from, to, startsAt, endsAt))
                {
                    throw new ProblemException(422, ProblemTypes.WindowDoesNotCoverEvent,
                        "The reservation must cover the event's start and end.",
                        new Dictionary<string, object?> { ["eventStartsAt"] = startsAt, ["eventEndsAt"] = endsAt });
                }

                // Design §4.2: expired holds of the venue (and of this event) are released in the booking transaction.
                await ledger.ReleaseExpiredAsync(venueId, now, ExpiredBatch, null, c);
                foreach (var other in expiredOfEvent.Where(v => v != venueId))
                {
                    await ledger.ReleaseExpiredAsync(other, now, ExpiredBatch, null, c);
                }

                var existing = await db.VenueReservations.AsNoTracking()
                    .Where(r => r.EventId == eventId && (r.Status == BookingStatus.Held || r.Status == BookingStatus.Confirmed))
                    .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(c);
                if (existing is { } existingId)
                {
                    throw ProblemException.Conflict(ProblemTypes.ReservationExists,
                        "The event already has an active venue reservation. Release it first.",
                        new Dictionary<string, object?> { ["reservationId"] = existingId });
                }

                var price = VenueAvailabilityService.Price(venue, from, to);
                var reservation = new VenueReservation
                {
                    VenueId = venueId, EventId = eventId, During = new TimeWindow(from, to), Status = BookingStatus.Held,
                    HoldExpiresAt = now + options.Value.HoldDuration, Price = price.Amount, Currency = venue.Currency,
                };
                db.VenueReservations.Add(reservation);
                audit.Add(VenueAuditActions.ReservationHeld, VenueAuditActions.ReservationEntity, reservation.Id.ToString(), actorId,
                    new { from = (string?)null, to = nameof(BookingStatus.Held), venueId, eventId, holdExpiresAt = reservation.HoldExpiresAt });
                Outbox.Add(db, OutboxTypes.ReservationHeld, new
                {
                    reservationId = reservation.Id, venueId, eventId, from, to, holdExpiresAt = reservation.HoldExpiresAt,
                }, now);
                await db.SaveChangesAsync(c);
                return ToResponse(reservation, venue.Name);
            }, ct);
        }
        catch (DbUpdateException ex)
        {
            throw await VenueConflicts.TranslateAsync(db, ex, venueId, from, to, includeEventTitle: false, ct) ?? (Exception)ex;
        }
    }

    /// <summary>Held → Confirmed with one conditional UPDATE (only while the hold has not expired). Venue-scoped.</summary>
    public async Task<ReservationResponse> ConfirmAsync(Guid id, CancellationToken ct)
    {
        var (reservation, venue) = await LoadAsync(id, ct);
        if (!venues.CanConfirm(venue.ManagerId))
        {
            throw ProblemException.Forbidden("You can only confirm reservations at venues you manage.");
        }

        var userId = venues.UserId;
        return await db.InTransactionAsync(async c =>
        {
            await RawSql.LockVenueAsync(db, reservation.VenueId, c);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var confirmed = await db.Database.ExecuteSqlAsync(
                $"""
                 UPDATE venue_reservations
                    SET status = 'Confirmed', confirmed_by = {userId}, confirmed_at = {now}, updated_at = {now}, updated_by = {userId}
                  WHERE id = {id} AND status = 'Held' AND hold_expires_at > {now}
                 """, c);
            var current = await db.VenueReservations.AsNoTracking().FirstAsync(r => r.Id == id, c);
            if (confirmed != 1)
            {
                throw current.Status == BookingStatus.Held
                    ? ProblemException.Conflict(ProblemTypes.HoldExpired, "The hold has expired and can no longer be confirmed.",
                        new Dictionary<string, object?> { ["holdExpiresAt"] = current.HoldExpiresAt })
                    : InvalidState(current.Status, "Only held reservations can be confirmed.");
            }

            audit.Add(VenueAuditActions.ReservationConfirmed, VenueAuditActions.ReservationEntity, id.ToString(), userId,
                new { from = nameof(BookingStatus.Held), to = nameof(BookingStatus.Confirmed), current.VenueId, current.EventId });
            Outbox.Add(db, OutboxTypes.ReservationConfirmed, Payload(current), now);
            await db.SaveChangesAsync(c);
            return ToResponse(current, venue.Name);
        }, ct);
    }

    /// <summary>
    /// Held/Confirmed → Released, by the event's organizer (events.update_own), events.update_any, or a manager of
    /// the venue (reservations.confirm). Other organizers get 404; managers of other venues get 403.
    /// </summary>
    public async Task<ReservationResponse> ReleaseAsync(Guid id, string? reason, CancellationToken ct)
    {
        var (reservation, venue) = await LoadAsync(id, ct);
        var organizerId = await db.Events.IgnoreQueryFilters().Where(e => e.Id == reservation.EventId).Select(e => e.OrganizerId).FirstAsync(ct);
        var userId = venues.UserId;
        var allowed = (organizerId == userId && venues.Has(Permissions.Events.UpdateOwn)) || venues.Has(Permissions.Events.UpdateAny)
                      || venues.CanConfirm(venue.ManagerId);
        if (!allowed)
        {
            throw venues.Has(Permissions.Reservations.Confirm)
                ? ProblemException.Forbidden("You can only release reservations at venues you manage.")
                : ProblemException.NotFound("The reservation does not exist.");
        }

        var note = VenueService.Normalize(reason);
        return await db.InTransactionAsync(async c =>
        {
            await RawSql.LockVenueAsync(db, reservation.VenueId, c);
            var current = await db.VenueReservations.FirstAsync(r => r.Id == id, c);
            if (current.Status is not (BookingStatus.Held or BookingStatus.Confirmed))
            {
                throw InvalidState(current.Status, "Only held or confirmed reservations can be released.");
            }

            var previous = current.Status;
            var now = timeProvider.GetUtcNow().UtcDateTime;
            current.Status = BookingStatus.Released;
            audit.Add(VenueAuditActions.ReservationReleased, VenueAuditActions.ReservationEntity, id.ToString(), userId,
                new { from = previous.ToString(), to = nameof(BookingStatus.Released), reason = note, current.VenueId, current.EventId });
            Outbox.Add(db, OutboxTypes.ReservationReleased, Payload(current, note), now);
            await db.SaveChangesAsync(c);
            return ToResponse(current, venue.Name);
        }, ct);
    }

    /// <summary>Moves an unexpired hold's expiry later, up to created_at + Venues:MaxHoldDuration. Venue-scoped.</summary>
    public async Task<ReservationResponse> ExtendHoldAsync(Guid id, DateTime until, CancellationToken ct)
    {
        var (reservation, venue) = await LoadAsync(id, ct);
        if (!venues.CanConfirm(venue.ManagerId))
        {
            throw ProblemException.Forbidden("You can only extend holds at venues you manage.");
        }

        var userId = venues.UserId;
        return await db.InTransactionAsync(async c =>
        {
            await RawSql.LockVenueAsync(db, reservation.VenueId, c);
            var current = await db.VenueReservations.FirstAsync(r => r.Id == id, c);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (current.Status != BookingStatus.Held)
            {
                throw InvalidState(current.Status, "Only held reservations can be extended.");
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
            audit.Add(VenueAuditActions.HoldExtended, VenueAuditActions.ReservationEntity, id.ToString(), userId,
                new { previousHoldExpiresAt = expires, holdExpiresAt = until });
            await db.SaveChangesAsync(c);
            return ToResponse(current, venue.Name);
        }, ct);
    }

    /// <summary>
    /// The reservations calendar (reservations.read_any) with event title and organizer. Callers who manage venues but
    /// are not system administrators see only the venues they may manage.
    /// </summary>
    public async Task<PagedResponse<ReservationCalendarItem>> ListAsync(ReservationListQuery filter, PageRequest page, CancellationToken ct)
    {
        IQueryable<VenueReservation> query;
        if (filter.From is { } from && filter.To is { } to)
        {
            if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
            {
                throw ProblemException.Validation("to", error);
            }

            query = db.VenueReservations.FromSql(
                $"SELECT r.*, r.xmin FROM venue_reservations r WHERE r.during && tstzrange({from}, {to}, '[)')");
        }
        else if (filter.From is not null || filter.To is not null)
        {
            throw ProblemException.Validation("from", "Give both from and to, or neither.");
        }
        else
        {
            query = db.VenueReservations;
        }

        query = query.AsNoTracking();
        if (filter.VenueId is { } venueId)
        {
            query = query.Where(r => r.VenueId == venueId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        if (IsVenueScoped)
        {
            var manageable = venues.Manageable();
            query = query.Where(r => manageable.Any(v => v.Id == r.VenueId));
        }

        var total = await query.CountAsync(ct);
        var rows = await (
                from r in query
                join e in db.Events.IgnoreQueryFilters() on r.EventId equals e.Id
                join v in db.Venues.IgnoreQueryFilters() on r.VenueId equals v.Id
                orderby r.During, r.Id
                select new { r, e.Title, e.OrganizerId, VenueName = v.Name })
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);

        var organizerIds = rows.Select(x => x.OrganizerId).Distinct().ToList();
        var names = await db.UserProfiles.AsNoTracking().Where(p => organizerIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.FirstName + " " + p.LastName, ct);
        var items = rows.Select(x => new ReservationCalendarItem(
            x.r.Id, x.r.VenueId, x.VenueName, x.r.EventId, x.Title, x.OrganizerId, names.GetValueOrDefault(x.OrganizerId),
            x.r.During.Start, x.r.During.End, x.r.Status, x.r.HoldExpiresAt, Money.Format(x.r.Price), x.r.Currency,
            x.r.ConfirmedAt)).ToList();
        return PagedResponse<ReservationCalendarItem>.Create(items, page, total);
    }

    /// <summary>
    /// An event's reservations, newest first: its organizer (events.read_own), events.read_any, or reservations.read_any
    /// (venue managers who are not administrators: only reservations at venues they manage, else 404).
    /// </summary>
    public async Task<IReadOnlyList<ReservationResponse>> ListForEventAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct)
                 ?? throw ProblemException.NotFound("The event does not exist.");
        var userId = venues.UserId;
        var seesAll = (ev.OrganizerId == userId && venues.Has(Permissions.Events.ReadOwn)) || venues.Has(Permissions.Events.ReadAny)
                      || (venues.Has(Permissions.Reservations.ReadAny) && !IsVenueScoped);
        if (!seesAll && !venues.Has(Permissions.Reservations.ReadAny))
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        var query = db.VenueReservations.AsNoTracking().Where(r => r.EventId == eventId);
        if (!seesAll)
        {
            var manageable = venues.Manageable();
            query = query.Where(r => manageable.Any(v => v.Id == r.VenueId));
        }

        var rows = await (
                from r in query
                join v in db.Venues.IgnoreQueryFilters() on r.VenueId equals v.Id
                orderby r.CreatedAt descending, r.Id
                select new { r, v.Name })
            .ToListAsync(ct);
        if (!seesAll && rows.Count == 0)
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        return rows.Select(x => ToResponse(x.r, x.Name)).ToList();
    }

    /// <summary>Venue managers (venues.manage) who are not system administrators see only venues they can manage.</summary>
    private bool IsVenueScoped => venues.Has(Permissions.Venues.Manage) && !venues.IsSystemAdministrator;

    private async Task<(VenueReservation Reservation, Venue Venue)> LoadAsync(Guid id, CancellationToken ct)
    {
        var reservation = await db.VenueReservations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct)
                          ?? throw ProblemException.NotFound("The reservation does not exist.");
        var venue = await db.Venues.IgnoreQueryFilters().AsNoTracking().FirstAsync(v => v.Id == reservation.VenueId, ct);
        return (reservation, venue);
    }

    private static ProblemException InvalidState(BookingStatus status, string title) =>
        ProblemException.Conflict(ProblemTypes.InvalidState, title,
            new Dictionary<string, object?> { ["reservationStatus"] = status.ToString() });

    private static object Payload(VenueReservation r, string? reason = null) => new
    {
        reservationId = r.Id, r.VenueId, r.EventId, from = r.During.Start, to = r.During.End, reason,
    };

    internal static ReservationResponse ToResponse(VenueReservation r, string venueName) => new(
        r.Id, r.EventId, r.VenueId, venueName, r.During.Start, r.During.End, r.Status, r.HoldExpiresAt, Money.Format(r.Price),
        r.Currency, r.ConfirmedAt, r.ConfirmedBy, r.CreatedAt, r.UpdatedAt);
}
