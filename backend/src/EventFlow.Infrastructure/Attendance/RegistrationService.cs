using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Attendance;

/// <summary>
/// Registrations, tickets and the waitlist (docs/DATABASE_DESIGN.md §5.3). Every write runs in one transaction that
/// takes the locks in the same order: the event row <c>FOR SHARE</c> (so the event cannot be cancelled underneath),
/// then the ticket-type row (the conditional seat claim or <c>FOR UPDATE</c>). The database constraints are the
/// backstop: <c>sold &lt;= capacity</c>, one active registration per user and event, unique waitlist positions.
/// </summary>
public sealed class RegistrationService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, EventAccess access, AuditWriter audit, TimeProvider timeProvider)
{
    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    public async Task<RegistrationResponse> RegisterAsync(Guid eventId, Guid ticketTypeId, CancellationToken cancellationToken)
    {
        var userId = UserId;
        var registrationId = await db.InTransactionAsync(async ct =>
        {
            var now = Now();
            var ev = await LockOpenEventAsync(eventId, now, ct);
            if (ev.OrganizerId == userId)
            {
                throw ProblemException.Conflict(ProblemTypes.OwnEvent, "You cannot register for your own event.");
            }

            await EnsureTicketTypeAsync(eventId, ticketTypeId, ct);
            if (await HasActiveRegistrationAsync(eventId, userId, ct))
            {
                throw AlreadyRegistered();
            }

            if (!await ClaimSeatAsync(ticketTypeId, now, ct))
            {
                var tt = await db.TicketTypes.AsNoTracking().FirstAsync(t => t.Id == ticketTypeId, ct);
                if (!TicketTypeService.SalesOpen(tt, now))
                {
                    throw ProblemException.Conflict(ProblemTypes.SalesClosed, "Sales for this ticket type are closed.");
                }

                throw ProblemException.Conflict(ProblemTypes.SoldOut, "This ticket type is sold out. You can join the waitlist.",
                    new Dictionary<string, object?> { ["waitlistAvailable"] = true });
            }

            var registration = AddRegistration(eventId, userId, ticketTypeId, now);

            // A user who got a seat no longer needs to wait for one.
            await db.Waitlist.Where(w => w.EventId == eventId && w.UserId == userId && w.PromotedAt == null)
                .ExecuteDeleteAsync(ct);
            audit.Add(EventAuditActions.RegistrationCreated, EventAuditActions.RegistrationEntity, registration.Id.ToString(), userId,
                new { eventId, ticketTypeId });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_event_registrations_active"))
            {
                throw AlreadyRegistered();
            }

            return registration.Id;
        }, cancellationToken);

        return await GetRegistrationAsync(registrationId, cancellationToken);
    }

    /// <summary>
    /// Cancels the caller's registration and ticket until the event starts, frees the seat and gives it to the next
    /// person on the waitlist, all in one transaction.
    /// </summary>
    public async Task CancelAsync(Guid registrationId, CancellationToken cancellationToken)
    {
        var userId = UserId;
        var registration = await db.EventRegistrations.AsNoTracking()
                               .FirstOrDefaultAsync(r => r.Id == registrationId && r.UserId == userId, cancellationToken)
                           ?? throw ProblemException.NotFound("The registration does not exist.");
        if (registration.Status != RegistrationStatus.Registered)
        {
            throw NotCancellable("The registration is already cancelled.");
        }

        await db.InTransactionAsync(async ct =>
        {
            var now = Now();
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM events WHERE id = {registration.EventId} FOR SHARE", ct);
            var ev = await db.Events.AsNoTracking().FirstAsync(e => e.Id == registration.EventId, ct);
            if (ev.StartsAt is { } startsAt && startsAt <= now)
            {
                throw NotCancellable("The event has already started.");
            }

            await LockTicketTypeAsync(registration.TicketTypeId, ct);

            var ticketsCancelled = await db.Database.ExecuteSqlAsync(
                $"""
                 UPDATE tickets SET status = 'Cancelled', updated_at = {now}, updated_by = {userId}
                  WHERE registration_id = {registrationId} AND status = 'Valid'
                 """, ct);
            var registrationsCancelled = await db.Database.ExecuteSqlAsync(
                $"""
                 UPDATE event_registrations SET status = 'Cancelled', cancelled_at = {now}, updated_at = {now}, updated_by = {userId}
                  WHERE id = {registrationId} AND status = 'Registered'
                 """, ct);
            if (ticketsCancelled != 1 || registrationsCancelled != 1)
            {
                // Cancelled concurrently, or the ticket was already used at the door.
                throw NotCancellable("The registration can no longer be cancelled.");
            }

            await db.Database.ExecuteSqlAsync(
                $"UPDATE ticket_types SET sold = sold - 1, updated_at = {now} WHERE id = {registration.TicketTypeId}", ct);

            Outbox.Add(db, OutboxTypes.RegistrationCancelled,
                new { eventId = registration.EventId, userId, registrationId }, now);
            audit.Add(EventAuditActions.RegistrationCancelled, EventAuditActions.RegistrationEntity, registrationId.ToString(), userId,
                new { eventId = registration.EventId, ticketTypeId = registration.TicketTypeId });
            await db.SaveChangesAsync(ct);

            await PromoteNextAsync(registration.EventId, registration.TicketTypeId, now, ct);
            return true;
        }, cancellationToken);
    }

    public async Task<WaitlistResponse> JoinWaitlistAsync(Guid eventId, Guid ticketTypeId, CancellationToken cancellationToken)
    {
        var userId = UserId;
        var entryId = await db.InTransactionAsync(async ct =>
        {
            var now = Now();
            var ev = await LockOpenEventAsync(eventId, now, ct);
            if (ev.OrganizerId == userId)
            {
                throw ProblemException.Conflict(ProblemTypes.OwnEvent, "You cannot join the waitlist of your own event.");
            }

            await EnsureTicketTypeAsync(eventId, ticketTypeId, ct);
            await LockTicketTypeAsync(ticketTypeId, ct);
            var tt = await db.TicketTypes.AsNoTracking().FirstAsync(t => t.Id == ticketTypeId, ct);
            if (!TicketTypeService.SalesOpen(tt, now))
            {
                throw ProblemException.Conflict(ProblemTypes.SalesClosed, "Sales for this ticket type are closed.");
            }

            if (tt.Sold < tt.Capacity)
            {
                throw ProblemException.Conflict(ProblemTypes.WaitlistNotAvailable,
                    "Seats are still available. Register instead of joining the waitlist.");
            }

            if (await HasActiveRegistrationAsync(eventId, userId, ct))
            {
                throw AlreadyRegistered();
            }

            if (await db.Waitlist.AnyAsync(w => w.EventId == eventId && w.UserId == userId && w.PromotedAt == null, ct))
            {
                throw AlreadyWaitlisted();
            }

            // Positions are assigned under the ticket-type row lock; ux_waitlist_ticket_type_id_position is the backstop.
            var position = (await db.Waitlist.Where(w => w.TicketTypeId == ticketTypeId).MaxAsync(w => (int?)w.Position, ct) ?? 0) + 1;
            var entry = new WaitlistEntry { EventId = eventId, UserId = userId, TicketTypeId = ticketTypeId, Position = position };
            db.Waitlist.Add(entry);
            audit.Add(EventAuditActions.WaitlistJoined, EventAuditActions.WaitlistEntity, entry.Id.ToString(), userId,
                new { eventId, ticketTypeId, position });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_waitlist_active"))
            {
                throw AlreadyWaitlisted();
            }

            return entry.Id;
        }, cancellationToken);

        return (await WaitlistQuery(db.Waitlist.AsNoTracking().Where(w => w.Id == entryId)).ToListAsync(cancellationToken)).Single();
    }

    /// <summary>Leaves the waitlist (a hard delete, audited). Entries that were already promoted stay as history.</summary>
    public async Task LeaveWaitlistAsync(Guid entryId, CancellationToken ct)
    {
        var userId = UserId;
        var entry = await db.Waitlist.FirstOrDefaultAsync(w => w.Id == entryId && w.UserId == userId, ct)
                    ?? throw ProblemException.NotFound("The waitlist entry does not exist.");
        if (entry.PromotedAt is not null)
        {
            throw NotCancellable("This entry was already promoted to a registration. Cancel the registration instead.");
        }

        db.Waitlist.Remove(entry);
        audit.Add(EventAuditActions.WaitlistLeft, EventAuditActions.WaitlistEntity, entryId.ToString(), userId,
            new { eventId = entry.EventId, ticketTypeId = entry.TicketTypeId, position = entry.Position });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ProblemException.NotFound("The waitlist entry does not exist.");
        }
    }

    public async Task<PagedResponse<RegistrationResponse>> MyRegistrationsAsync(PageRequest page, CancellationToken ct)
    {
        var userId = UserId;
        var mine = db.EventRegistrations.AsNoTracking().Where(r => r.UserId == userId);
        var total = await mine.CountAsync(ct);
        var rows = await RegistrationQuery(mine.OrderByDescending(r => r.RegisteredAt).ThenBy(r => r.Id)
            .Skip(page.Skip).Take(page.PageSize)).ToListAsync(ct);
        return PagedResponse<RegistrationResponse>.Create(
            [.. rows.OrderByDescending(r => r.RegisteredAt).ThenBy(r => r.Id)], page, total);
    }

    public async Task<PagedResponse<TicketResponse>> MyTicketsAsync(PageRequest page, CancellationToken ct)
    {
        var userId = UserId;
        var total = await db.Tickets.CountAsync(t => db.EventRegistrations.Any(r => r.Id == t.RegistrationId && r.UserId == userId), ct);
        var rows = await TicketsOf(userId, ticketId: null).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return PagedResponse<TicketResponse>.Create(rows, page, total);
    }

    /// <summary>One of the caller's tickets with its event. Someone else's ticket answers 404, like a missing one.</summary>
    public async Task<TicketResponse> MyTicketAsync(Guid id, CancellationToken ct) =>
        await TicketsOf(UserId, id).FirstOrDefaultAsync(ct)
        ?? throw ProblemException.NotFound("The ticket does not exist.");

    /// <summary>The user's tickets (or one of them), newest first; filters run before the projection so EF can translate them.</summary>
    private IQueryable<TicketResponse> TicketsOf(Guid userId, Guid? ticketId) =>
        from t in db.Tickets.AsNoTracking()
        join r in db.EventRegistrations on t.RegistrationId equals r.Id
        join e in db.Events.IgnoreQueryFilters() on r.EventId equals e.Id
        join tt in db.TicketTypes on r.TicketTypeId equals tt.Id
        where r.UserId == userId && (ticketId == null || t.Id == ticketId)
        orderby t.IssuedAt descending, t.Id
        select new TicketResponse(t.Id, r.Id, new EventRef(e.Id, e.Title, e.Slug, e.StartsAt, e.EndsAt, e.TimeZone),
            tt.Name, t.Status, t.IssuedAt);

    public async Task<PagedResponse<WaitlistResponse>> MyWaitlistAsync(PageRequest page, CancellationToken ct)
    {
        var userId = UserId;
        var mine = db.Waitlist.AsNoTracking().Where(w => w.UserId == userId);
        var total = await mine.CountAsync(ct);
        var rows = await WaitlistQuery(mine.OrderByDescending(w => w.CreatedAt).ThenBy(w => w.Id)
            .Skip(page.Skip).Take(page.PageSize)).ToListAsync(ct);
        return PagedResponse<WaitlistResponse>.Create(
            [.. rows.OrderByDescending(w => w.JoinedAt).ThenBy(w => w.Id)], page, total);
    }

    public const int DashboardItems = 5;

    /// <summary>The caller's dashboard: only their own registrations, tickets, waitlist entries and notifications.</summary>
    public async Task<DashboardResponse> DashboardAsync(CancellationToken ct)
    {
        var userId = UserId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var upcoming =
            from r in db.EventRegistrations.AsNoTracking()
            join e in db.Events on r.EventId equals e.Id
            where r.UserId == userId && r.Status == RegistrationStatus.Registered && (e.EndsAt == null || e.EndsAt >= now)
            select r;
        var upcomingCount = await upcoming.CountAsync(ct);
        var next = (await RegistrationQuery(upcoming).ToListAsync(ct))
            .OrderBy(r => r.Event.StartsAt ?? DateTime.MaxValue).ThenBy(r => r.Id).Take(DashboardItems).ToList();
        var validTickets = await (
            from t in db.Tickets.AsNoTracking()
            join r in db.EventRegistrations on t.RegistrationId equals r.Id
            where r.UserId == userId && t.Status == TicketStatus.Valid
            select t.Id).CountAsync(ct);
        var waitlist = await db.Waitlist.AsNoTracking().CountAsync(w => w.UserId == userId && w.PromotedAt == null, ct);
        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && n.ReadAt == null, ct);
        var recent = await db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(DashboardItems).ToListAsync(ct);
        return new DashboardResponse(upcomingCount, next, validTickets, waitlist, unread,
            [.. recent.Select(Notifications.NotificationService.ToResponse)]);
    }

    /// <summary>The attendees of an event: its organizer (<c>attendees.read_own_events</c>) or <c>attendees.read_any</c>.</summary>
    public async Task<PagedResponse<AttendeeResponse>> AttendeesAsync(Guid eventId, AttendeeQuery filter, PageRequest page, CancellationToken ct)
    {
        await access.LoadAsync(eventId, Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny, track: false, ct);

        var query =
            from r in db.EventRegistrations.AsNoTracking()
            join u in db.Users on r.UserId equals u.Id
            join p in db.UserProfiles on r.UserId equals p.UserId
            join tt in db.TicketTypes on r.TicketTypeId equals tt.Id
            join t in db.Tickets on r.Id equals t.RegistrationId into tickets
            from t in tickets.DefaultIfEmpty()
            join c in db.CheckIns on t.Id equals c.TicketId into checkIns
            from c in checkIns.DefaultIfEmpty()
            where r.EventId == eventId
            select new { r, u.Email, p.FirstName, p.LastName, TicketTypeName = tt.Name, TicketStatus = (TicketStatus?)t.Status, CheckedInAt = (DateTime?)c.CheckedInAt };

        if (filter.Status is { } status)
        {
            query = query.Where(x => x.r.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var pattern = "%" + EventService.EscapeLike(filter.Q.Trim()) + "%";
            query = query.Where(x => EF.Functions.ILike(x.FirstName + " " + x.LastName, pattern, "\\")
                                     || EF.Functions.ILike(x.Email!, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.LastName).ThenBy(x => x.FirstName).ThenBy(x => x.r.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .Select(x => new AttendeeResponse(x.r.Id, x.r.UserId, x.FirstName, x.LastName, x.Email ?? "", x.r.TicketTypeId,
                x.TicketTypeName, x.r.Status, x.r.RegisteredAt, x.r.CancelledAt, x.TicketStatus, x.CheckedInAt))
            .ToListAsync(ct);
        return PagedResponse<AttendeeResponse>.Create(rows, page, total);
    }

    /// <summary>
    /// Gives the freed seat to the first waiting user who is not already registered. Runs inside the caller's
    /// transaction, with the ticket-type row already locked.
    /// </summary>
    private async Task PromoteNextAsync(Guid eventId, Guid ticketTypeId, DateTime now, CancellationToken ct)
    {
        var next = await db.Waitlist
            .Where(w => w.TicketTypeId == ticketTypeId && w.PromotedAt == null
                        && !db.EventRegistrations.Any(r => r.EventId == w.EventId && r.UserId == w.UserId
                                                          && r.Status == RegistrationStatus.Registered))
            .OrderBy(w => w.Position).FirstOrDefaultAsync(ct);
        if (next is null || !await ClaimSeatAsync(ticketTypeId, now, ct))
        {
            return;
        }

        var registration = AddRegistration(eventId, next.UserId, ticketTypeId, now);
        next.PromotedAt = now;
        Outbox.Add(db, OutboxTypes.RegistrationPromoted,
            new { eventId, userId = next.UserId, registrationId = registration.Id, waitlistEntryId = next.Id }, now);
        audit.Add(EventAuditActions.RegistrationPromoted, EventAuditActions.RegistrationEntity, registration.Id.ToString(),
            currentUser.UserId, new { eventId, ticketTypeId, waitlistEntryId = next.Id, position = next.Position });
        await db.SaveChangesAsync(ct);
    }

    private EventRegistration AddRegistration(Guid eventId, Guid userId, Guid ticketTypeId, DateTime now)
    {
        var registration = new EventRegistration
        {
            EventId = eventId, UserId = userId, TicketTypeId = ticketTypeId, Status = RegistrationStatus.Registered,
            RegisteredAt = now,
        };
        db.EventRegistrations.Add(registration);
        db.Tickets.Add(new Ticket { RegistrationId = registration.Id, Code = TicketCodes.New(), IssuedAt = now });
        return registration;
    }

    /// <summary>The §5.3 seat claim: one conditional UPDATE, so concurrent claims can never oversell.</summary>
    private async Task<bool> ClaimSeatAsync(Guid ticketTypeId, DateTime now, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"""
             UPDATE ticket_types SET sold = sold + 1, updated_at = {now}
              WHERE id = {ticketTypeId} AND sold < capacity
                AND (sales_starts_at IS NULL OR sales_starts_at <= {now})
                AND (sales_ends_at IS NULL OR sales_ends_at > {now})
             """, ct) == 1;

    /// <summary>Locks the event FOR SHARE and checks that it is Published and has not ended. Others are 404 / 409.</summary>
    private async Task<Event> LockOpenEventAsync(Guid eventId, DateTime now, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM events WHERE id = {eventId} AND deleted_at IS NULL FOR SHARE", ct);
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId && e.Status == EventStatus.Published, ct)
                 ?? throw ProblemException.NotFound("The event does not exist.");
        if (ev.EndsAt is { } endsAt && endsAt <= now)
        {
            throw ProblemException.Conflict(ProblemTypes.RegistrationClosed, "The event has already ended.");
        }

        return ev;
    }

    private async Task LockTicketTypeAsync(Guid ticketTypeId, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM ticket_types WHERE id = {ticketTypeId} FOR UPDATE", ct);

    private async Task EnsureTicketTypeAsync(Guid eventId, Guid ticketTypeId, CancellationToken ct)
    {
        if (!await db.TicketTypes.AnyAsync(t => t.Id == ticketTypeId && t.EventId == eventId, ct))
        {
            throw ProblemException.NotFound("The ticket type does not exist.");
        }
    }

    private Task<bool> HasActiveRegistrationAsync(Guid eventId, Guid userId, CancellationToken ct) =>
        db.EventRegistrations.AnyAsync(r => r.EventId == eventId && r.UserId == userId && r.Status == RegistrationStatus.Registered, ct);

    private async Task<RegistrationResponse> GetRegistrationAsync(Guid id, CancellationToken ct) =>
        (await RegistrationQuery(db.EventRegistrations.AsNoTracking().Where(r => r.Id == id)).ToListAsync(ct)).Single();

    private IQueryable<RegistrationResponse> RegistrationQuery(IQueryable<EventRegistration> registrations) =>
        from r in registrations
        join e in db.Events.IgnoreQueryFilters() on r.EventId equals e.Id
        join tt in db.TicketTypes on r.TicketTypeId equals tt.Id
        join t in db.Tickets on r.Id equals t.RegistrationId into tickets
        from t in tickets.DefaultIfEmpty()
        select new RegistrationResponse(
            r.Id, new EventRef(e.Id, e.Title, e.Slug, e.StartsAt, e.EndsAt, e.TimeZone), tt.Id, tt.Name, r.Status,
            r.RegisteredAt, r.CancelledAt, (Guid?)t.Id, (TicketStatus?)t.Status);

    private IQueryable<WaitlistResponse> WaitlistQuery(IQueryable<WaitlistEntry> entries) =>
        from w in entries
        join e in db.Events.IgnoreQueryFilters() on w.EventId equals e.Id
        join tt in db.TicketTypes on w.TicketTypeId equals tt.Id
        select new WaitlistResponse(w.Id, new EventRef(e.Id, e.Title, e.Slug, e.StartsAt, e.EndsAt, e.TimeZone), tt.Id,
            tt.Name, w.Position, w.CreatedAt, w.PromotedAt);

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static ProblemException AlreadyRegistered() =>
        ProblemException.Conflict(ProblemTypes.AlreadyRegistered, "You are already registered for this event.");

    private static ProblemException AlreadyWaitlisted() =>
        ProblemException.Conflict(ProblemTypes.AlreadyWaitlisted, "You are already on the waitlist for this event.");

    private static ProblemException NotCancellable(string title) => ProblemException.Conflict(ProblemTypes.NotCancellable, title);
}
