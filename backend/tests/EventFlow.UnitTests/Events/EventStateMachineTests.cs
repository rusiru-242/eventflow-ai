using EventFlow.Domain.Attendance;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Events;
using FluentAssertions;

namespace EventFlow.UnitTests.Events;

public class EventStateMachineTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_table_matches_the_documented_lifecycle()
    {
        var owner = TransitionActor.Organizer | TransitionActor.Admin;
        EventStateMachine.Transitions.Select(t => (t.From, t.To, t.Actors)).Should().BeEquivalentTo(new[]
        {
            (EventStatus.Draft, EventStatus.Submitted, owner),
            (EventStatus.Draft, EventStatus.Cancelled, owner),
            (EventStatus.Draft, EventStatus.UnderReview, owner),
            (EventStatus.Submitted, EventStatus.Planning, TransitionActor.System),
            (EventStatus.Planning, EventStatus.ProposalReady, TransitionActor.System),
            (EventStatus.Planning, EventStatus.PlanningFailed, TransitionActor.System),
            (EventStatus.PlanningFailed, EventStatus.Planning, TransitionActor.Organizer | TransitionActor.System),
            (EventStatus.PlanningFailed, EventStatus.Draft, owner),
            (EventStatus.ProposalReady, EventStatus.UnderReview, TransitionActor.Organizer | TransitionActor.System),
            (EventStatus.UnderReview, EventStatus.Approved, TransitionActor.System),
            (EventStatus.UnderReview, EventStatus.ChangesRequested, TransitionActor.System),
            (EventStatus.UnderReview, EventStatus.Rejected, TransitionActor.System),
            (EventStatus.ChangesRequested, EventStatus.Submitted, owner),
            (EventStatus.ChangesRequested, EventStatus.Draft, owner),
            (EventStatus.ChangesRequested, EventStatus.UnderReview, owner),
            (EventStatus.Approved, EventStatus.Scheduled, owner | TransitionActor.System),
            (EventStatus.Scheduled, EventStatus.Published, owner),
            (EventStatus.Scheduled, EventStatus.Cancelled, owner),
            (EventStatus.Published, EventStatus.Completed, owner | TransitionActor.System),
            (EventStatus.Published, EventStatus.Cancelled, owner),
        });
    }

    [Fact]
    public void Terminal_statuses_have_no_way_out()
    {
        foreach (var status in new[] { EventStatus.Completed, EventStatus.Cancelled, EventStatus.Rejected })
        {
            EventStateMachine.IsTerminal(status).Should().BeTrue();
            EventStateMachine.AllowedTargets(status).Should().BeEmpty();
        }

        Enum.GetValues<EventStatus>().Where(s => !EventStateMachine.IsTerminal(s))
            .Should().OnlyContain(s => EventStateMachine.AllowedTargets(s).Any(), "every other status leads somewhere");
    }

    [Theory]
    [InlineData(EventStatus.Draft, EventStatus.Published)]
    [InlineData(EventStatus.Draft, EventStatus.Completed)]
    [InlineData(EventStatus.Published, EventStatus.Draft)]
    [InlineData(EventStatus.Cancelled, EventStatus.Published)]
    [InlineData(EventStatus.Scheduled, EventStatus.Completed)]
    public void Transitions_outside_the_table_are_refused(EventStatus from, EventStatus to)
    {
        EventStateMachine.CanTransition(from, to).Should().BeFalse();
        EventStateMachine.MayTrigger(from, to, TransitionActor.Admin | TransitionActor.Organizer | TransitionActor.System).Should().BeFalse();
    }

    [Fact]
    public void Only_the_listed_actors_may_trigger_a_transition()
    {
        EventStateMachine.MayTrigger(EventStatus.UnderReview, EventStatus.Approved, TransitionActor.Organizer).Should().BeFalse();
        EventStateMachine.MayTrigger(EventStatus.UnderReview, EventStatus.Approved, TransitionActor.System).Should().BeTrue();
        EventStateMachine.MayTrigger(EventStatus.Scheduled, EventStatus.Published, TransitionActor.Admin).Should().BeTrue();
        EventStateMachine.MayTrigger(EventStatus.Scheduled, EventStatus.Published, TransitionActor.System).Should().BeFalse();
    }

    [Fact]
    public void The_manual_approval_path_is_owner_driven_and_decisions_stay_with_the_system()
    {
        EventStateMachine.MayTrigger(EventStatus.Draft, EventStatus.UnderReview, TransitionActor.Organizer).Should().BeTrue();
        EventStateMachine.MayTrigger(EventStatus.ChangesRequested, EventStatus.UnderReview, TransitionActor.Admin).Should().BeTrue();
        EventStateMachine.MayTrigger(EventStatus.Approved, EventStatus.Scheduled, TransitionActor.Organizer).Should().BeTrue();
        foreach (var outcome in new[] { EventStatus.Approved, EventStatus.Rejected, EventStatus.ChangesRequested })
        {
            EventStateMachine.MayTrigger(EventStatus.UnderReview, outcome, TransitionActor.Organizer | TransitionActor.Admin)
                .Should().BeFalse("only an approval decision closes a review");
        }

        EventStateMachine.CanTransition(EventStatus.Draft, EventStatus.Approved).Should().BeFalse();
        EventStateMachine.CanTransition(EventStatus.UnderReview, EventStatus.Scheduled).Should().BeFalse();
        EventStateMachine.CanTransition(EventStatus.Rejected, EventStatus.UnderReview).Should().BeFalse();
    }

    [Fact]
    public void The_api_exposes_only_owner_transitions_of_this_phase()
    {
        EventService.ExposedTransitions.Should().BeEquivalentTo(new[]
        {
            (EventStatus.Draft, EventStatus.Cancelled),
            (EventStatus.Scheduled, EventStatus.Published),
            (EventStatus.Scheduled, EventStatus.Cancelled),
            (EventStatus.Published, EventStatus.Cancelled),
            (EventStatus.Published, EventStatus.Completed),
        });
        EventService.ExposedTransitions.Should().OnlyContain(t =>
            EventStateMachine.MayTrigger(t.From, t.To, TransitionActor.Organizer));
    }

    [Fact]
    public void Publishing_needs_dates_visibility_and_a_ticket_type_selling_before_the_end()
    {
        var ev = Event(EventStatus.Scheduled);
        EventStateMachine.Guard(ev, EventStatus.Published, [], Now).Should().ContainSingle(p => p.Contains("ticket type", StringComparison.Ordinal));

        var tooLate = TicketType(salesEndsAt: ev.EndsAt!.Value.AddHours(1));
        EventStateMachine.Guard(ev, EventStatus.Published, [tooLate], Now).Should().NotBeEmpty();
        EventStateMachine.Guard(ev, EventStatus.Published, [TicketType(null)], Now).Should().BeEmpty();

        var undated = Event(EventStatus.Scheduled, dated: false);
        EventStateMachine.Guard(undated, EventStatus.Published, [TicketType(null)], Now).Should().NotBeEmpty();
    }

    [Fact]
    public void Completing_needs_the_event_to_have_ended()
    {
        var ev = Event(EventStatus.Published);
        EventStateMachine.Guard(ev, EventStatus.Completed, [], ev.EndsAt!.Value.AddMinutes(-1)).Should().NotBeEmpty();
        EventStateMachine.Guard(ev, EventStatus.Completed, [], ev.EndsAt!.Value).Should().BeEmpty();
    }

    [Theory]
    [InlineData(EventStatus.Draft, EventField.All)]
    [InlineData(EventStatus.ChangesRequested, EventField.All)]
    [InlineData(EventStatus.Scheduled, EventField.Description | EventField.Visibility)]
    [InlineData(EventStatus.Published, EventField.Description | EventField.Visibility)]
    [InlineData(EventStatus.Submitted, EventField.None)]
    [InlineData(EventStatus.Approved, EventField.None)]
    [InlineData(EventStatus.Completed, EventField.None)]
    [InlineData(EventStatus.Cancelled, EventField.None)]
    public void Editable_fields_follow_the_status(EventStatus status, EventField expected) =>
        EventEditRules.EditableFields(status).Should().Be(expected);

    [Fact]
    public void Ticket_types_are_editable_before_publishing_and_extendable_after()
    {
        Enum.GetValues<EventStatus>().Where(EventEditRules.TicketTypesEditable).Should().BeEquivalentTo(
            [EventStatus.Draft, EventStatus.ChangesRequested, EventStatus.Approved, EventStatus.Scheduled]);
        Enum.GetValues<EventStatus>().Where(EventEditRules.TicketTypesExtendable).Should().Equal(EventStatus.Published);
    }

    private static Event Event(EventStatus status, bool dated = true) => new()
    {
        Title = "T", Slug = "t", Status = status, Visibility = EventVisibility.Public,
        StartsAt = dated ? Now.AddDays(1) : null, EndsAt = dated ? Now.AddDays(1).AddHours(3) : null,
    };

    private static TicketType TicketType(DateTime? salesEndsAt) => new()
    {
        Name = "General", Currency = "LKR", Capacity = 10, SalesEndsAt = salesEndsAt,
    };
}
