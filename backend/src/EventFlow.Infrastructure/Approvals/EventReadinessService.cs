using System.Globalization;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Events;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>
/// One line of the readiness checklist. <see cref="RequiredFor"/> names the commands (<c>submit</c>, <c>schedule</c>,
/// <c>publish</c>) that refuse to run while it is not <see cref="Ok"/>. <see cref="ExpiresAt"/> is a hold expiry, if any.
/// <see cref="Detail"/> never contains times: they are the separate UTC fields, which clients show in the event's time zone.
/// </summary>
public sealed record ReadinessItem(
    string Key, string Label, bool Ok, string Detail, string? Link, IReadOnlyList<string> RequiredFor, DateTime? ExpiresAt = null,
    DateTime? StartsAt = null, DateTime? EndsAt = null);

/// <summary>
/// A command that applies to the event in its current status. <see cref="Allowed"/> is what the command would do now:
/// false with the <see cref="Reasons"/> it would answer (or a missing permission).
/// </summary>
public sealed record ReadinessAction(string Action, bool Allowed, IReadOnlyList<string> Reasons);

public sealed record ReadinessResponse(
    Guid EventId, EventStatus Status, IReadOnlyList<ReadinessAction> Actions, IReadOnlyList<ReadinessItem> Items,
    IReadOnlyList<RuleResultResponse> Warnings, DateTime EvaluatedAt, string Version, string TimeZone);

/// <summary>
/// GET /events/{id}/readiness: the checklist the organizer portal shows before submit, schedule and publish, and the
/// actions that apply in the current status. Every check comes from <see cref="EventPreconditions"/> (the functions the
/// commands run) over the same facts (<see cref="ApprovalService.LoadFactsAsync"/>), read without locks: a snapshot that
/// a concurrent change can make stale, never a different rule.
/// </summary>
public sealed class EventReadinessService(
    EventAccess events, ApprovalService approvals, ICurrentUserAccessor currentUser, TimeProvider timeProvider)
{
    public const string Submit = "submit";
    public const string Schedule = "schedule";
    public const string Publish = "publish";

    private static readonly HashSet<EventStatus> Cancellable =
        [.. EventService.ExposedTransitions.Where(t => t.To == EventStatus.Cancelled).Select(t => t.From)];

    private static readonly HashSet<EventStatus> PastApproval =
        [EventStatus.Approved, EventStatus.Scheduled, EventStatus.Published, EventStatus.Completed];

    public async Task<ReadinessResponse> GetAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await events.ForReadAsync(eventId, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var facts = await approvals.LoadFactsAsync(ev, now, trackResources: false, trackBudget: false, ct);
        var submit = EventPreconditions.ForSubmit(facts);
        var schedule = EventPreconditions.ForSchedule(facts);
        var publish = EventPreconditions.ForPublish(facts);

        var submittable = ApprovalService.SubmittableStatuses.Contains(ev.Status);
        ApprovalPolicy? policy = null;
        if (submittable && submit.Ok)
        {
            policy = await approvals.MatchingPolicyAsync(ev, facts.Budget!, facts.Lines, ct);
        }

        var latest = (await approvals.ForEventAsync(eventId, ct)).FirstOrDefault()?.Request;
        var link = $"/organizer/events/{eventId}";
        var items = new List<ReadinessItem>
        {
            DatesItem(facts, link),
            VenueItem(facts, link),
            VenueConfirmedItem(facts, link),
            AllocationsItem(schedule, facts, link),
            BudgetItem(facts, link),
            RulesItem(facts, link),
        };
        if (submittable)
        {
            items.Add(new ReadinessItem("approval-route", "Approval route", submit.Ok && policy is not null,
                !submit.Ok ? "Checked when the items above are ready."
                : policy is not null ? $"Will be reviewed under the policy \"{policy.Name}\"."
                : "No active approval policy matches this event. An administrator must add or activate one.",
                $"{link}/approvals", [Submit]));
        }

        items.Add(ApprovalItem(ev.Status, latest, link));
        items.Add(TicketTypesItem(facts, publish, link));

        var actions = Actions(ev, facts, submit, schedule, publish, policy, submittable);
        return new ReadinessResponse(eventId, ev.Status, actions, items, facts.Warnings, now,
            ev.RowVersion.ToString(CultureInfo.InvariantCulture), ev.TimeZone);
    }

    private List<ReadinessAction> Actions(
        Event ev, EventFacts facts, SubmitCheck submit, ScheduleCheck schedule, IReadOnlyList<GuardProblem> publish,
        ApprovalPolicy? policy, bool submittable)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        var owner = ev.OrganizerId == userId;
        bool May(string own) => (owner && currentUser.HasPermission(own)) || currentUser.HasPermission(Permissions.Events.UpdateAny);
        var mayUpdate = May(Permissions.Events.UpdateOwn);
        var mayPublish = May(Permissions.Events.PublishOwn);
        var mayCancel = May(Permissions.Events.CancelOwn);
        const string NoPermission = "You do not have permission to make this change.";

        var actions = new List<ReadinessAction>();
        void Add(string action, bool permitted, IEnumerable<string> reasons)
        {
            var list = permitted ? reasons.ToList() : [NoPermission];
            actions.Add(new ReadinessAction(action, list.Count == 0, list));
        }

        if (EventEditRules.EditableFields(ev.Status) != EventField.None)
        {
            Add("edit", mayUpdate, []);
        }

        if (submittable)
        {
            var reasons = submit.Problems.Concat(submit.RuleFailures.Select(r => r.Message)).ToList();
            if (submit.Ok && policy is null)
            {
                reasons.Add("No active approval policy matches this event. An administrator must add or activate one.");
            }

            Add(Submit, mayUpdate, reasons);
        }

        if (ev.Status == EventStatus.Approved)
        {
            Add(Schedule, mayUpdate,
                schedule.Problems.Concat(schedule.Pending.Select(p => p.Message)).Concat(schedule.RuleFailures.Select(r => r.Message)));
        }

        if (ev.Status == EventStatus.Scheduled)
        {
            Add(Publish, mayPublish, publish.Select(p => p.Message));
        }

        if (ev.Status == EventStatus.Published)
        {
            Add("complete", mayPublish, EventPreconditions.ForComplete(facts).Select(p => p.Message));
        }

        if (Cancellable.Contains(ev.Status))
        {
            Add("cancel", mayCancel, []);
        }

        if (ev.Status == EventStatus.Draft)
        {
            Add("delete", mayUpdate, []);
        }

        return actions;
    }

    private static ReadinessItem DatesItem(EventFacts facts, string link)
    {
        var set = EventPreconditions.HasDates(facts);
        return new ReadinessItem("dates", "Start and end time", set, set ? "Set." : EventPreconditions.NeedsDates, link,
            [Submit, Schedule, Publish], StartsAt: facts.Event.StartsAt, EndsAt: facts.Event.EndsAt);
    }

    private static ReadinessItem VenueItem(EventFacts facts, string link)
    {
        var reservation = facts.CoveringReservation;
        var detail = !EventPreconditions.HasDates(facts) ? "Set the dates first."
            : reservation is null ? EventPreconditions.NeedsActiveReservation
            : reservation.Status == BookingStatus.Held ? "Held until the hold expires or the venue confirms it."
            : "Confirmed by the venue.";
        return new ReadinessItem("venue-reservation", "Venue reservation covering the dates", reservation is not null, detail,
            $"{link}/venues", [Submit, Schedule], reservation?.Status == BookingStatus.Held ? reservation.HoldExpiresAt : null);
    }

    private static ReadinessItem VenueConfirmedItem(EventFacts facts, string link)
    {
        var reservation = facts.CoveringReservation;
        var ok = reservation?.Status == BookingStatus.Confirmed;
        return new ReadinessItem("venue-confirmed", "Venue confirmed by its manager", ok,
            ok ? "Confirmed." : reservation is null ? "No reservation yet." : EventPreconditions.ReservationUnconfirmed,
            $"{link}/venues", [Schedule]);
    }

    private static ReadinessItem AllocationsItem(ScheduleCheck schedule, EventFacts facts, string link)
    {
        var waiting = schedule.Pending.Count(p => p.Kind == "allocation");
        var total = facts.Allocations.Count;
        var detail = total == 0 ? "No equipment allocated (optional)."
            : waiting == 0 ? $"{total} allocation(s), all confirmed."
            : $"{waiting} of {total} allocation(s) waiting for a resource manager to confirm.";
        var nextExpiry = facts.Allocations.Where(a => a.Status == BookingStatus.Held).Min(a => a.HoldExpiresAt);
        return new ReadinessItem("allocations", "Equipment allocations confirmed", waiting == 0, detail, $"{link}/resources", [Schedule],
            nextExpiry);
    }

    private static ReadinessItem BudgetItem(EventFacts facts, string link) =>
        new("budget", "Budget with at least one item", EventPreconditions.HasBudgetItems(facts),
            facts.Budget is null ? EventPreconditions.NeedsBudget
            : facts.Lines.Count == 0 ? EventPreconditions.NeedsBudgetItem
            : $"{facts.Lines.Count} item(s), planned {facts.Evaluation!.Total} {facts.Budget.Currency}.",
            $"{link}/budget", [Submit, Schedule]);

    private static ReadinessItem RulesItem(EventFacts facts, string link)
    {
        var blocking = facts.BlockingFailures;
        var warnings = facts.Warnings.Count;
        var detail = facts.Budget is null ? "Checked once the event has a budget."
            : blocking.Count > 0 ? string.Join(" ", blocking.Select(r => r.Message))
            : warnings > 0 ? $"No blocking failures; {warnings} warning(s) the reviewers will see."
            : "All budget rules pass.";
        return new ReadinessItem("budget-rules", "No blocking budget rule failures", blocking.Count == 0, detail, $"{link}/budget",
            [Submit, Schedule]);
    }

    private static ReadinessItem ApprovalItem(EventStatus status, ApprovalSummary? latest, string link)
    {
        var ok = PastApproval.Contains(status);
        var detail = latest is null ? "Not submitted for approval yet."
            : $"Latest request: {latest.Status} ({latest.Approvals} of {latest.MinApprovals} approval(s), reviewed by {latest.RequiredRole}).";
        return new ReadinessItem("approval", "Approved", ok, detail, $"{link}/approvals", [Schedule]);
    }

    private static ReadinessItem TicketTypesItem(EventFacts facts, IReadOnlyList<GuardProblem> publish, string link)
    {
        var problems = publish.Where(p => p.Code is GuardProblem.TicketTypes or GuardProblem.Visibility).ToList();
        var detail = problems.Count > 0 ? string.Join(" ", problems.Select(p => p.Message))
            : $"{facts.TicketTypes.Count} ticket type(s) on sale before the event ends.";
        return new ReadinessItem("ticket-types", "Ticket types ready for publishing", problems.Count == 0, detail, $"{link}/tickets", [Publish]);
    }
}
