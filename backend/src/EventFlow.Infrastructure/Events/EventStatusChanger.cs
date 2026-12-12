using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Events;

/// <summary>
/// The only way an event changes status. In one transaction: locks the event row, checks the transition table and
/// its guards, updates the event (xmin), writes <c>event_status_history</c> and an audit entry. Cancelling also
/// cancels every active registration and ticket, clears the waitlist, cancels the venue reservation (Phase 06) and
/// writes <c>event.cancelled</c> / <c>reservation.cancelled</c> outbox messages.
/// Illegal transitions throw 409 <c>invalid-transition</c>; failed guards 409 <c>transition-guard-failed</c>.
/// </summary>
public sealed class EventStatusChanger(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit, ReservationLedger reservations, AllocationLedger allocations,
    TimeProvider timeProvider)
{
    public async Task<Event> ChangeAsync(
        Guid eventId, EventStatus to, TransitionActor actor, string? reason, uint? expectedVersion = null,
        CancellationToken cancellationToken = default) =>
        await db.InTransactionAsync(async ct =>
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM events WHERE id = {eventId} AND deleted_at IS NULL FOR UPDATE", ct);
            var ev = await db.Events.FirstOrDefaultAsync(e => e.Id == eventId, ct)
                     ?? throw ProblemException.NotFound("The event does not exist.");

            if (expectedVersion is { } version && version != ev.RowVersion)
            {
                throw new ProblemException(412, ProblemTypes.PreconditionFailed,
                    "The event was changed by someone else. Reload it and try again.");
            }

            var from = ev.Status;
            if (!EventStateMachine.CanTransition(from, to))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidTransition,
                    $"An event cannot move from {from} to {to}.",
                    new Dictionary<string, object?>
                    {
                        ["from"] = from.ToString(),
                        ["to"] = to.ToString(),
                        ["allowed"] = EventStateMachine.AllowedTargets(from).Select(s => s.ToString()).ToArray(),
                    });
            }

            if (!EventStateMachine.MayTrigger(from, to, actor))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidTransition,
                    $"The transition from {from} to {to} cannot be triggered by {actor}.");
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var ticketTypes = await db.TicketTypes.AsNoTracking().Where(t => t.EventId == eventId).ToListAsync(ct);
            var problems = EventStateMachine.Guard(ev, to, ticketTypes, now);
            if (problems.Count > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.TransitionGuardFailed,
                    $"The event cannot move to {to} yet.", new Dictionary<string, object?> { ["problems"] = problems });
            }

            ev.Status = to;
            if (to == EventStatus.Published)
            {
                ev.PublishedAt = now;
            }

            if (to == EventStatus.Cancelled)
            {
                ev.CancelledAt = now;
                ev.CancellationReason = reason;
            }

            var actorId = actor == TransitionActor.System ? null : currentUser.UserId;
            db.EventStatusHistory.Add(new EventStatusHistory
            {
                EventId = eventId, FromStatus = from, ToStatus = to, ChangedBy = actorId, Reason = reason, ChangedAt = now,
            });
            audit.Add(EventAuditActions.StatusChanged, EventAuditActions.EventEntity, eventId.ToString(), actorId,
                new { from = from.ToString(), to = to.ToString(), actor = actor.ToString(), reason });

            await db.SaveChangesAsync(ct);

            if (to == EventStatus.Cancelled)
            {
                await CancelAttendanceAsync(eventId, actorId, reason, now, ct);
            }

            return ev;
        }, cancellationToken);

    /// <summary>Cancels registrations and tickets, clears the waitlist and queues one outbox message per affected user.</summary>
    private async Task CancelAttendanceAsync(Guid eventId, Guid? actorId, string? reason, DateTime now, CancellationToken ct)
    {
        var registered = await db.EventRegistrations
            .Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Registered)
            .Select(r => new { r.Id, r.UserId }).ToListAsync(ct);
        var registrationIds = registered.Select(r => r.Id).ToList();

        var tickets = await db.Tickets
            .Where(t => registrationIds.Contains(t.RegistrationId) && t.Status == TicketStatus.Valid)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, TicketStatus.Cancelled)
                .SetProperty(t => t.UpdatedAt, now)
                .SetProperty(t => t.UpdatedBy, actorId), ct);

        await db.EventRegistrations
            .Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Registered)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, RegistrationStatus.Cancelled)
                .SetProperty(r => r.CancelledAt, now)
                .SetProperty(r => r.UpdatedAt, now)
                .SetProperty(r => r.UpdatedBy, actorId), ct);

        await db.TicketTypes.Where(t => t.EventId == eventId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Sold, 0)
                .SetProperty(t => t.UpdatedAt, now)
                .SetProperty(t => t.UpdatedBy, actorId), ct);

        var waiting = await db.Waitlist.Where(w => w.EventId == eventId && w.PromotedAt == null)
            .Select(w => w.UserId).ToListAsync(ct);
        await db.Waitlist.Where(w => w.EventId == eventId && w.PromotedAt == null).ExecuteDeleteAsync(ct);

        foreach (var registration in registered)
        {
            Outbox.Add(db, OutboxTypes.EventCancelled,
                new { eventId, userId = registration.UserId, registrationId = registration.Id, kind = "registration", reason }, now);
        }

        foreach (var userId in waiting)
        {
            Outbox.Add(db, OutboxTypes.EventCancelled, new { eventId, userId, kind = "waitlist", reason }, now);
        }

        // The event row is locked (FOR UPDATE) above; then venues, then equipment rows (LockOrder).
        var venueReservations = await reservations.EndForEventAsync(
            eventId, Domain.Common.BookingStatus.Cancelled, "event_cancelled", now, actorId, ct);
        var equipmentAllocations = await allocations.EndForEventAsync(eventId, "event_cancelled", now, actorId, ct);

        audit.Add(EventAuditActions.EventCancelled, EventAuditActions.EventEntity, eventId.ToString(), actorId,
            new
            {
                registrationsCancelled = registered.Count, ticketsCancelled = tickets, waitlistCleared = waiting.Count,
                reservationsCancelled = venueReservations.Count, allocationsReleased = equipmentAllocations.Count,
            });
        await db.SaveChangesAsync(ct);
    }
}
