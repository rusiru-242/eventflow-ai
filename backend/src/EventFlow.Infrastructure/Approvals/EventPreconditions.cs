using EventFlow.Domain.Attendance;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Budgeting;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>
/// What the manual path's commands decide on, read by <see cref="ApprovalService.LoadFactsAsync"/>. The commands read it
/// inside their transaction after taking their locks; the readiness checklist reads it without locks (a snapshot).
/// </summary>
public sealed record EventFacts(
    Event Event,
    IReadOnlyList<VenueReservation> Reservations,
    IReadOnlyList<ResourceAllocation> Allocations,
    EventBudget? Budget,
    IReadOnlyList<BudgetLine> Lines,
    BudgetEvaluationResponse? Evaluation,
    IReadOnlyCollection<TicketType> TicketTypes,
    DateTime Now)
{
    /// <summary>The active (Confirmed, or Held and unexpired) reservation whose window covers the event's dates.</summary>
    public VenueReservation? CoveringReservation =>
        Event.StartsAt is { } startsAt && Event.EndsAt is { } endsAt
            ? Reservations.FirstOrDefault(r => r.During.Start <= startsAt && r.During.End >= endsAt)
            : null;

    public IReadOnlyList<RuleResultResponse> BlockingFailures =>
        Evaluation?.Results.Where(r => !r.Passed && r.Severity == RuleSeverity.Blocking).ToList() ?? [];

    public IReadOnlyList<RuleResultResponse> Warnings =>
        Evaluation?.Results.Where(r => !r.Passed && r.Severity == RuleSeverity.Warning).ToList() ?? [];
}

/// <summary>Submit for approval: <see cref="Problems"/> and Blocking <see cref="RuleFailures"/> (both empty = allowed).</summary>
public sealed record SubmitCheck(IReadOnlyList<string> Problems, IReadOnlyList<RuleResultResponse> RuleFailures)
{
    public bool Ok => Problems.Count == 0 && RuleFailures.Count == 0;
}

/// <summary>Schedule: missing data (<see cref="Problems"/>), holds a manager still has to confirm, Blocking rule failures.</summary>
public sealed record ScheduleCheck(
    IReadOnlyList<string> Problems, IReadOnlyList<PendingConfirmation> Pending, IReadOnlyList<RuleResultResponse> RuleFailures,
    VenueReservation? Reservation)
{
    public bool Ok => Problems.Count == 0 && Pending.Count == 0 && RuleFailures.Count == 0;
}

/// <summary>
/// The preconditions of submit-for-approval, schedule and publish, in one place. <see cref="ApprovalService.SubmitAsync"/>,
/// <see cref="SchedulingService.ScheduleAsync"/>, the publish transition (<see cref="EventStateMachine.Check"/>) and
/// the readiness checklist (<see cref="EventReadinessService"/>) all call these, so the checklist cannot disagree with
/// what the commands enforce. Status checks (which command applies in which status) stay with the commands.
/// </summary>
public static class EventPreconditions
{
    public const string NeedsDates = "The event needs a start and an end time.";
    public const string NeedsActiveReservation = "The event needs an active (Held or Confirmed) venue reservation covering its dates.";
    public const string NeedsCoveringReservation = "The event needs an active venue reservation covering its dates.";
    public const string NeedsBudget = "The event needs a budget.";
    public const string NeedsBudgetItem = "The budget needs at least one item.";
    public const string ReservationUnconfirmed = "The venue reservation is waiting for a venue manager to confirm it.";
    public const string AllocationUnconfirmed = "The equipment allocation is waiting for a resource manager to confirm it.";

    public static bool HasDates(EventFacts facts) => facts.Event.StartsAt is not null && facts.Event.EndsAt is not null;

    public static bool HasBudgetItems(EventFacts facts) => facts.Budget is not null && facts.Lines.Count > 0;

    /// <summary>Dates; an active venue reservation covering them; a budget with at least one line; no Blocking rule failure.</summary>
    public static SubmitCheck ForSubmit(EventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var problems = new List<string>();
        if (!HasDates(facts))
        {
            problems.Add(NeedsDates);
        }
        else if (facts.CoveringReservation is null)
        {
            problems.Add(NeedsActiveReservation);
        }

        AddBudgetProblems(facts, problems);
        return new SubmitCheck(problems, facts.BlockingFailures);
    }

    /// <summary>
    /// Dates; a covering reservation that is Confirmed; every active allocation Confirmed; a budget with lines and no
    /// Blocking rule failure.
    /// </summary>
    public static ScheduleCheck ForSchedule(EventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var problems = new List<string>();
        var pending = new List<PendingConfirmation>();
        var reservation = facts.CoveringReservation;
        if (!HasDates(facts))
        {
            problems.Add(NeedsDates);
        }
        else if (reservation is null)
        {
            problems.Add(NeedsCoveringReservation);
        }
        else if (reservation.Status != BookingStatus.Confirmed)
        {
            pending.Add(new PendingConfirmation("reservation", reservation.Id, reservation.Status, reservation.HoldExpiresAt,
                ReservationUnconfirmed));
        }

        pending.AddRange(facts.Allocations.Where(a => a.Status != BookingStatus.Confirmed).Select(a =>
            new PendingConfirmation("allocation", a.Id, a.Status, a.HoldExpiresAt, AllocationUnconfirmed)));

        AddBudgetProblems(facts, problems);
        return new ScheduleCheck(problems, pending, facts.BlockingFailures, reservation);
    }

    /// <summary>The publish guard of the state machine (dates, visibility, ticket types with a sales window).</summary>
    public static IReadOnlyList<GuardProblem> ForPublish(EventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return EventStateMachine.Check(facts.Event, EventStatus.Published, facts.TicketTypes, facts.Now);
    }

    /// <summary>The complete guard (the event has ended).</summary>
    public static IReadOnlyList<GuardProblem> ForComplete(EventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return EventStateMachine.Check(facts.Event, EventStatus.Completed, facts.TicketTypes, facts.Now);
    }

    private static void AddBudgetProblems(EventFacts facts, List<string> problems)
    {
        if (facts.Budget is null)
        {
            problems.Add(NeedsBudget);
        }
        else if (facts.Lines.Count == 0)
        {
            problems.Add(NeedsBudgetItem);
        }
    }
}
