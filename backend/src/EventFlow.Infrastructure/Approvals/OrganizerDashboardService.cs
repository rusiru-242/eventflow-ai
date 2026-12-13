using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Approvals;

public sealed record StatusCount(EventStatus Status, int Count);

/// <summary>An event on the dashboard with its registrations (Registered only) and the capacity of its ticket types.</summary>
public sealed record DashboardEvent(
    Guid Id, string Title, string Slug, EventStatus Status, DateTime? StartsAt, DateTime? EndsAt, string TimeZone, int Registered,
    int Capacity);

/// <summary>
/// Something the organizer should do or watch. <see cref="Kind"/>: <c>hold-expiring</c>, <c>changes-requested</c>,
/// <c>awaiting-approval</c>, <c>awaiting-confirmations</c>, <c>ready-to-schedule</c>, <c>ready-to-publish</c>.
/// <see cref="Link"/> is the organizer portal page that handles it.
/// </summary>
public sealed record PendingAction(string Kind, Guid EventId, string EventTitle, string Message, DateTime? DueAt, string Link);

public sealed record RegistrationTotals(int Registered, int CheckedIn, IReadOnlyList<DashboardEvent> ByEvent);

public sealed record OrganizerDashboardResponse(
    int TotalEvents, IReadOnlyList<StatusCount> EventsByStatus, IReadOnlyList<DashboardEvent> Upcoming,
    IReadOnlyList<PendingAction> PendingActions, RegistrationTotals Registrations, DateTime GeneratedAt);

/// <summary>
/// GET /organizer/dashboard: the caller's own events only. "Ready to schedule" and "ready to publish" come from
/// <see cref="EventPreconditions"/>, the checks the commands run, so the dashboard never promises an action the API refuses.
/// </summary>
public sealed class OrganizerDashboardService(
    EventFlowDbContext db, ApprovalService approvals, ICurrentUserAccessor currentUser, TimeProvider timeProvider)
{
    public static readonly TimeSpan ExpiringWithin = TimeSpan.FromHours(48);

    /// <summary>At most this many events are checked for schedule/publish readiness (the oldest-starting first).</summary>
    public const int MaxReadinessChecks = 50;

    public const int UpcomingCount = 5;
    public const int ChartEvents = 10;

    private static readonly EventStatus[] Upcoming = [EventStatus.Scheduled, EventStatus.Published];
    private static readonly EventStatus[] WithAttendance = [EventStatus.Scheduled, EventStatus.Published, EventStatus.Completed];

    public async Task<OrganizerDashboardResponse> GetAsync(CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var mine = db.Events.AsNoTracking().Where(e => e.OrganizerId == userId);

        var byStatus = await mine.GroupBy(e => e.Status).Select(g => new StatusCount(g.Key, g.Count())).ToListAsync(ct);
        var events = await mine
            .Select(e => new { e.Id, e.Title, e.Slug, e.Status, e.StartsAt, e.EndsAt, e.TimeZone })
            .ToListAsync(ct);
        var ids = events.Select(e => e.Id).ToList();

        var registered = await db.EventRegistrations.AsNoTracking()
            .Where(r => ids.Contains(r.EventId) && r.Status == RegistrationStatus.Registered)
            .GroupBy(r => r.EventId).Select(g => new { EventId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EventId, x => x.Count, ct);
        var capacity = await db.TicketTypes.AsNoTracking().Where(t => ids.Contains(t.EventId))
            .GroupBy(t => t.EventId).Select(g => new { EventId = g.Key, Capacity = g.Sum(t => t.Capacity) })
            .ToDictionaryAsync(x => x.EventId, x => x.Capacity, ct);
        var checkedIn = await (
            from c in db.CheckIns.AsNoTracking()
            join t in db.Tickets on c.TicketId equals t.Id
            join r in db.EventRegistrations on t.RegistrationId equals r.Id
            where ids.Contains(r.EventId)
            select c.TicketId).Distinct().CountAsync(ct);

        DashboardEvent Card(Guid id, string title, string slug, EventStatus status, DateTime? starts, DateTime? ends, string zone) =>
            new(id, title, slug, status, starts, ends, zone, registered.GetValueOrDefault(id), capacity.GetValueOrDefault(id));

        var upcoming = events.Where(e => Upcoming.Contains(e.Status) && e.EndsAt >= now)
            .OrderBy(e => e.StartsAt).ThenBy(e => e.Id).Take(UpcomingCount)
            .Select(e => Card(e.Id, e.Title, e.Slug, e.Status, e.StartsAt, e.EndsAt, e.TimeZone)).ToList();
        var chart = events.Where(e => WithAttendance.Contains(e.Status))
            .OrderByDescending(e => e.StartsAt).ThenBy(e => e.Id).Take(ChartEvents)
            .Select(e => Card(e.Id, e.Title, e.Slug, e.Status, e.StartsAt, e.EndsAt, e.TimeZone)).ToList();

        var titles = events.ToDictionary(e => e.Id, e => e.Title);
        var actions = new List<PendingAction>();
        actions.AddRange(await ExpiringHoldsAsync(ids, titles, now, ct));
        foreach (var e in events.Where(e => e.Status == EventStatus.ChangesRequested))
        {
            actions.Add(new PendingAction("changes-requested", e.Id, e.Title,
                "The reviewers asked for changes. Update the event and submit it again.", null, $"/organizer/events/{e.Id}/approvals"));
        }

        foreach (var e in events.Where(e => e.Status == EventStatus.UnderReview))
        {
            actions.Add(new PendingAction("awaiting-approval", e.Id, e.Title, "Waiting for the reviewers' decision.", null,
                $"/organizer/events/{e.Id}/approvals"));
        }

        var toCheck = events.Where(e => e.Status is EventStatus.Approved or EventStatus.Scheduled)
            .OrderBy(e => e.StartsAt).ThenBy(e => e.Id).Take(MaxReadinessChecks).Select(e => e.Id).ToList();
        var full = await db.Events.AsNoTracking().Where(e => toCheck.Contains(e.Id)).ToListAsync(ct);
        foreach (var ev in full.OrderBy(e => e.StartsAt).ThenBy(e => e.Id))
        {
            var facts = await approvals.LoadFactsAsync(ev, now, trackResources: false, trackBudget: false, ct);
            var link = $"/organizer/events/{ev.Id}";
            if (ev.Status == EventStatus.Approved)
            {
                var check = EventPreconditions.ForSchedule(facts);
                actions.Add(check.Ok
                    ? new PendingAction("ready-to-schedule", ev.Id, ev.Title, "Approved and confirmed: schedule it to lock the budget.", null, link)
                    : check.Pending.Count > 0 && check.Problems.Count == 0 && check.RuleFailures.Count == 0
                        ? new PendingAction("awaiting-confirmations", ev.Id, ev.Title,
                            $"Approved; waiting for {check.Pending.Count} confirmation(s) from venue or resource managers.",
                            check.Pending.Min(p => p.HoldExpiresAt), link)
                        : new PendingAction("awaiting-confirmations", ev.Id, ev.Title,
                            string.Join(" ", check.Problems.Concat(check.Pending.Select(p => p.Message)).Concat(check.RuleFailures.Select(r => r.Message))),
                            null, link));
            }
            else if (EventPreconditions.ForPublish(facts).Count == 0)
            {
                actions.Add(new PendingAction("ready-to-publish", ev.Id, ev.Title, "Scheduled with ticket types: publish it to open registration.",
                    ev.StartsAt, link));
            }
        }

        return new OrganizerDashboardResponse(events.Count,
            [.. byStatus.OrderBy(s => s.Status)], upcoming,
            [.. actions.OrderBy(a => a.DueAt ?? DateTime.MaxValue).ThenBy(a => a.EventTitle, StringComparer.Ordinal)],
            new RegistrationTotals(registered.Values.Sum(), checkedIn, chart), now);
    }

    /// <summary>Held venue reservations and allocations of the caller's events that expire within 48 hours.</summary>
    private async Task<List<PendingAction>> ExpiringHoldsAsync(
        List<Guid> ids, Dictionary<Guid, string> titles, DateTime now, CancellationToken ct)
    {
        var until = now + ExpiringWithin;
        var reservations = await db.VenueReservations.AsNoTracking()
            .Where(r => ids.Contains(r.EventId) && r.Status == BookingStatus.Held && r.HoldExpiresAt > now && r.HoldExpiresAt <= until)
            .Select(r => new { r.EventId, r.HoldExpiresAt }).ToListAsync(ct);
        var allocations = await db.ResourceAllocations.AsNoTracking()
            .Where(a => ids.Contains(a.EventId) && a.Status == BookingStatus.Held && a.HoldExpiresAt > now && a.HoldExpiresAt <= until)
            .GroupBy(a => a.EventId).Select(g => new { EventId = g.Key, Count = g.Count(), First = g.Min(a => a.HoldExpiresAt) })
            .ToListAsync(ct);
        return
        [
            .. reservations.Select(r => new PendingAction("hold-expiring", r.EventId, titles[r.EventId],
                "The venue hold expires soon. Submit for approval (which extends it) or ask the venue manager to confirm.",
                r.HoldExpiresAt, $"/organizer/events/{r.EventId}/venues")),
            .. allocations.Select(a => new PendingAction("hold-expiring", a.EventId, titles[a.EventId],
                $"{a.Count} equipment hold(s) expire soon.", a.First, $"/organizer/events/{a.EventId}/resources")),
        ];
    }
}
