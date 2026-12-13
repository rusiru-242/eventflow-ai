using EventFlow.Domain.Attendance;

namespace EventFlow.Domain.Events;

/// <summary>Who triggers an event status transition.</summary>
[Flags]
public enum TransitionActor
{
    None = 0,

    /// <summary>The event's organizer (with the matching <c>_own</c> permission).</summary>
    Organizer = 1,

    /// <summary>Staff with <c>events.update_any</c>.</summary>
    Admin = 2,

    /// <summary>A backend workflow: planning (Phases 13–17), approvals (Phase 08), proposal execution.</summary>
    System = 4,
}

/// <summary>One failed transition rule: a stable code and the message the API returns.</summary>
public sealed record GuardProblem(string Code, string Message)
{
    public const string Dates = "dates";
    public const string Visibility = "visibility";
    public const string TicketTypes = "ticket-types";
    public const string NotEnded = "not-ended";
}

/// <summary>One allowed transition and who may trigger it.</summary>
public sealed record EventTransition(EventStatus From, EventStatus To, TransitionActor Actors);

/// <summary>
/// The event lifecycle (docs/SYSTEM_ARCHITECTURE.md "Event lifecycle"). Every status change goes through this
/// table: anything not listed is an invalid transition. Completed, Cancelled and Rejected are terminal.
/// Guards (<see cref="Guard"/>) add data rules for some targets.
/// </summary>
public static class EventStateMachine
{
    private const TransitionActor Owner = TransitionActor.Organizer | TransitionActor.Admin;

    public static IReadOnlyList<EventTransition> Transitions { get; } =
    [
        new(EventStatus.Draft, EventStatus.Submitted, Owner),
        new(EventStatus.Draft, EventStatus.Cancelled, Owner),
        new(EventStatus.Draft, EventStatus.UnderReview, Owner),
        new(EventStatus.Submitted, EventStatus.Planning, TransitionActor.System),
        new(EventStatus.Planning, EventStatus.ProposalReady, TransitionActor.System),
        new(EventStatus.Planning, EventStatus.PlanningFailed, TransitionActor.System),
        new(EventStatus.PlanningFailed, EventStatus.Planning, TransitionActor.Organizer | TransitionActor.System),
        new(EventStatus.PlanningFailed, EventStatus.Draft, Owner),
        new(EventStatus.ProposalReady, EventStatus.UnderReview, TransitionActor.Organizer | TransitionActor.System),
        // Manual path (Phase 08): Draft/ChangesRequested → UnderReview through POST /events/{id}/submit-for-approval,
        // the review outcome through approval decisions (System), Approved → Scheduled through POST /events/{id}/schedule.
        new(EventStatus.UnderReview, EventStatus.Approved, TransitionActor.System),
        new(EventStatus.UnderReview, EventStatus.ChangesRequested, TransitionActor.System),
        new(EventStatus.UnderReview, EventStatus.Rejected, TransitionActor.System),
        new(EventStatus.ChangesRequested, EventStatus.Submitted, Owner),
        new(EventStatus.ChangesRequested, EventStatus.Draft, Owner),
        new(EventStatus.ChangesRequested, EventStatus.UnderReview, Owner),
        new(EventStatus.Approved, EventStatus.Scheduled, Owner | TransitionActor.System),
        new(EventStatus.Scheduled, EventStatus.Published, Owner),
        new(EventStatus.Scheduled, EventStatus.Cancelled, Owner),
        new(EventStatus.Published, EventStatus.Completed, Owner | TransitionActor.System),
        new(EventStatus.Published, EventStatus.Cancelled, Owner),
    ];

    public static IReadOnlySet<EventStatus> Terminal { get; } =
        new HashSet<EventStatus> { EventStatus.Completed, EventStatus.Cancelled, EventStatus.Rejected };

    private static readonly Dictionary<(EventStatus, EventStatus), EventTransition> ByPair =
        Transitions.ToDictionary(t => (t.From, t.To));

    public static bool IsTerminal(EventStatus status) => Terminal.Contains(status);

    public static EventTransition? Find(EventStatus from, EventStatus to) => ByPair.GetValueOrDefault((from, to));

    public static bool CanTransition(EventStatus from, EventStatus to) => ByPair.ContainsKey((from, to));

    public static IEnumerable<EventStatus> AllowedTargets(EventStatus from) =>
        Transitions.Where(t => t.From == from).Select(t => t.To);

    /// <summary>True if <paramref name="actor"/> may trigger the transition (false for unknown transitions).</summary>
    public static bool MayTrigger(EventStatus from, EventStatus to, TransitionActor actor) =>
        Find(from, to) is { } transition && (transition.Actors & actor) != 0;

    /// <summary>
    /// Data rules for the target status. Returns the problems (empty = allowed):
    /// Approved/Scheduled need dates; Published needs dates, a visibility and at least one ticket type whose sales
    /// window ends before the event ends; Completed needs the event to have ended.
    /// </summary>
    public static IReadOnlyList<string> Guard(Event ev, EventStatus to, IReadOnlyCollection<TicketType> ticketTypes, DateTime utcNow) =>
        [.. Check(ev, to, ticketTypes, utcNow).Select(p => p.Message)];

    /// <summary><see cref="Guard"/> with a code per problem, so the readiness checklist can tell the rules apart.</summary>
    public static IReadOnlyList<GuardProblem> Check(Event ev, EventStatus to, IReadOnlyCollection<TicketType> ticketTypes, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(ticketTypes);
        var problems = new List<GuardProblem>();
        var hasDates = ev.StartsAt is not null && ev.EndsAt is not null;

        if (to is EventStatus.Approved or EventStatus.Scheduled or EventStatus.Published && !hasDates)
        {
            problems.Add(new(GuardProblem.Dates, "The event needs a start and an end time."));
        }

        if (to == EventStatus.Published)
        {
            if (!Enum.IsDefined(ev.Visibility))
            {
                problems.Add(new(GuardProblem.Visibility, "The event needs a visibility (Public or Private)."));
            }

            if (ticketTypes.Count == 0)
            {
                problems.Add(new(GuardProblem.TicketTypes, "The event needs at least one ticket type."));
            }
            else if (hasDates && !ticketTypes.Any(t => SalesEndBeforeEventEnd(t, ev.EndsAt!.Value)))
            {
                problems.Add(new(GuardProblem.TicketTypes, "At least one ticket type must have a sales window that ends before the event ends."));
            }
        }

        if (to == EventStatus.Completed && (ev.EndsAt is null || utcNow < ev.EndsAt.Value))
        {
            problems.Add(new(GuardProblem.NotEnded, "The event can be completed only after it has ended."));
        }

        return problems;
    }

    /// <summary>A sales window with no end closes when the event ends, so it counts as ending before it.</summary>
    private static bool SalesEndBeforeEventEnd(TicketType ticketType, DateTime eventEnd) =>
        ticketType.SalesEndsAt is null || ticketType.SalesEndsAt.Value <= eventEnd;
}
