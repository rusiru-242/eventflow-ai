using EventFlow.Application.Common;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>
/// Manual execution: Approved → Scheduled in one transaction (events.update_own owner or events.update_any).
/// <para>
/// Under the global lock order (event row, venue advisory locks, equipment rows, budget row) it re-checks that the
/// event is Approved, its venue reservation covers the dates and is Confirmed, every active allocation is Confirmed, and
/// the budget has lines and no Blocking rule failures (409 <c>not-ready-to-schedule</c> lists what is pending). It then
/// locks the budget (status Locked, locked_by/at), moves the event to Scheduled and writes <c>event.scheduled</c> and the
/// audit rows. Any failure rolls all of it back.
/// </para>
/// <para>
/// <b>Calling it twice</b> is not an error that needs retrying: the second call finds the event Scheduled and answers 409
/// <c>invalid-state</c> without changing anything (documented in docs/API_DOCUMENTATION.md).
/// </para>
/// </summary>
public sealed class SchedulingService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, EventAccess events, EventStatusChanger statusChanger, ApprovalService approvals,
    AuditWriter audit, TimeProvider timeProvider)
{
    public async Task<ScheduleResponse> ScheduleAsync(Guid eventId, CancellationToken ct)
    {
        var owner = await events.ForUpdateAsync(eventId, ct);
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        var actor = owner.OrganizerId == userId ? TransitionActor.Organizer : TransitionActor.Admin;

        return await db.InTransactionAsync(async c =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            // 1. The event row.
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, c)
                     ?? throw ProblemException.NotFound("The event does not exist.");
            if (ev.Status != EventStatus.Approved)
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    $"Only Approved events can be scheduled; this one is {ev.Status}.",
                    new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
            }

            // 2–3. Venues and equipment; then re-read the holds under the locks.
            await approvals.LockResourcesAsync(eventId, now, c);
            var (reservations, allocations) = await approvals.ActiveResourcesAsync(eventId, now, track: false, c);

            // 4. The budget row.
            await BudgetService.LockBudgetAsync(db, eventId, c);
            var budget = await db.EventBudgets.FirstOrDefaultAsync(b => b.EventId == eventId, c);

            var problems = new List<string>();
            var pending = new List<PendingConfirmation>();
            var reservation = ev.StartsAt is { } startsAt && ev.EndsAt is { } endsAt
                ? reservations.FirstOrDefault(r => r.During.Start <= startsAt && r.During.End >= endsAt)
                : null;
            if (ev.StartsAt is null || ev.EndsAt is null)
            {
                problems.Add("The event needs a start and an end time.");
            }
            else if (reservation is null)
            {
                problems.Add("The event needs an active venue reservation covering its dates.");
            }
            else if (reservation.Status != BookingStatus.Confirmed)
            {
                pending.Add(new PendingConfirmation("reservation", reservation.Id, reservation.Status, reservation.HoldExpiresAt,
                    "The venue reservation is waiting for a venue manager to confirm it."));
            }

            pending.AddRange(allocations.Where(a => a.Status != BookingStatus.Confirmed).Select(a =>
                new PendingConfirmation("allocation", a.Id, a.Status, a.HoldExpiresAt,
                    "The equipment allocation is waiting for a resource manager to confirm it.")));

            var lines = budget is null ? [] : await BudgetService.ActiveLinesAsync(db, budget.Id, c);
            if (budget is null)
            {
                problems.Add("The event needs a budget.");
            }
            else if (lines.Count == 0)
            {
                problems.Add("The budget needs at least one item.");
            }

            var ruleFailures = budget is null
                ? []
                : (await BudgetService.EvaluateAsync(db, budget, lines, now, c)).Results
                    .Where(r => !r.Passed && r.Severity == RuleSeverity.Blocking).ToList();
            if (problems.Count > 0 || pending.Count > 0 || ruleFailures.Count > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.NotReadyToSchedule, "The event cannot be scheduled yet.",
                    new Dictionary<string, object?> { ["pending"] = pending, ["problems"] = problems, ["ruleFailures"] = ruleFailures });
            }

            // Lock the budget first and write it, then move the event: one transaction, so all or nothing.
            budget!.Status = BudgetStatus.Locked;
            budget.LockedAt = now;
            budget.LockedBy = userId;
            audit.Add(BudgetAuditActions.BudgetLocked, BudgetAuditActions.BudgetEntity, budget.Id.ToString(), userId,
                new { eventId, planned = Money.Format(lines.Sum(l => l.Amount)), limit = Money.Format(budget.TotalLimit), budget.Currency });
            await db.SaveChangesAsync(c);

            await statusChanger.ChangeAsync(eventId, EventStatus.Scheduled, actor, "Scheduled", null, c);

            var allocationIds = allocations.Select(a => a.Id).ToList();
            audit.Add(ApprovalAuditActions.EventScheduled, EventAuditActions.EventEntity, eventId.ToString(), userId,
                new { budgetId = budget.Id, reservationId = reservation!.Id, allocationIds });
            Outbox.Add(db, OutboxTypes.EventScheduled, new
            {
                eventId, budgetId = budget.Id, reservationId = reservation.Id, venueId = reservation.VenueId, allocationIds, scheduledBy = userId,
                startsAt = ev.StartsAt, endsAt = ev.EndsAt,
            }, now);
            await db.SaveChangesAsync(c);
            return new ScheduleResponse(eventId, EventStatus.Scheduled, budget.Id, budget.Status, now, reservation.Id, allocationIds);
        }, ct);
    }
}
