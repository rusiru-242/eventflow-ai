using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>
/// Phase 08 test 5, the full manual path: event → reservation hold → allocation hold → budget with accepted suggestions →
/// submit → two approvals (quorum) → venue and resource managers confirm → schedule → publish → an attendee registers.
/// Every state, history row, audit row and outbox message is checked.
/// </summary>
public class ManualPathTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task The_manual_path_runs_end_to_end_and_leaves_venue_resources_and_budget_consistent()
    {
        var policy = await kit.PolicyAsync(ApprovalKit.HighValue, minApprovals: 2, sortOrder: 10, name: "High-value manual event");
        var organizer = await kit.OrganizerAsync();

        // Event, holds, budget (suggestions plus a large catering line, so the high-value policy applies), ticket type.
        var prepared = await kit.PreparedEventAsync(totalLimit: "2000000.00");
        var ev = prepared.EventId;
        await kit.ItemAsync(ev, "Catering", 500m, "2500.00");
        await kit.ItemAsync(ev, "Other", 1m, "75000.00");
        var ticketType = (await kit.Events.AddTicketTypeAsync(ev, capacity: 50))["id"]!.GetValue<Guid>();
        (await kit.EventStatusAsync(ev)).Should().Be("Draft");
        var budget = await kit.BudgetAsync(ev);
        var planned = budget["planned"]!.GetValue<string>();
        decimal.Parse(planned, System.Globalization.CultureInfo.InvariantCulture).Should().BeGreaterThan(1_000_000m);

        // The generic transition endpoint points at the dedicated one.
        var generic = await kit.Events.TransitionAsync(ev, "UnderReview", organizer);
        await EventKit.ShouldBeProblemAsync(generic, HttpStatusCode.Conflict, "transition-not-available");
        (await EventKit.JsonAsync(generic))["use"]!.GetValue<string>().Should().Contain("submit-for-approval");

        // Submit.
        var submitted = await EventKit.JsonAsync(await kit.SubmitAsync(ev));
        var request = submitted["request"]!["id"]!.GetValue<Guid>();
        submitted["request"]!["policyId"]!.GetValue<Guid>().Should().Be(policy);
        submitted["request"]!["status"]!.GetValue<string>().Should().Be("Pending");
        submitted["holdsExtended"]!.AsArray().Should().HaveCount(1 + prepared.AllocationIds.Count);
        (await kit.EventStatusAsync(ev)).Should().Be("UnderReview");
        (await kit.CountAsync($"SELECT count(*) FROM venue_reservations WHERE id = '{prepared.ReservationId}' AND hold_expires_at > now() + interval '6 days'"))
            .Should().Be(1, "the hold now covers the review window");
        (await kit.CountAsync($"SELECT count(*) FROM resource_allocations WHERE event_id = '{ev}' AND hold_expires_at > now() + interval '6 days'"))
            .Should().Be(prepared.AllocationIds.Count);
        await EventKit.ShouldBeProblemAsync(await kit.AddItemAsync(ev, "Other", 1m, "1.00"), HttpStatusCode.Conflict, "not-editable");

        // The inbox of each approver shows it; the detail has everything a reviewer needs.
        var approver = await kit.ApproverAsync();
        var approver2 = await kit.Approver2Async();
        var inbox = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/approvals?status=Pending", approver));
        inbox["items"]!.AsArray().Should().Contain(i => i!["id"]!.GetValue<Guid>() == request);
        var detail = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/approvals/{request}", approver2));
        detail["budget"]!["planned"]!.GetValue<string>().Should().Be(planned);
        detail["budget"]!["evaluation"]!["hasBlockingFailures"]!.GetValue<bool>().Should().BeFalse();
        detail["reservation"]!["id"]!.GetValue<Guid>().Should().Be(prepared.ReservationId);
        detail["allocations"]!.AsArray().Should().HaveCount(prepared.AllocationIds.Count);
        detail["event"]!["title"]!.GetValue<string>().Should().NotBeEmpty();

        // First approval: quorum not reached yet.
        var first = await EventKit.JsonAsync(await kit.DecideAsync(request, "Approve", approver, "Looks good"));
        first["request"]!["status"]!.GetValue<string>().Should().Be("Pending");
        first["request"]!["approvals"]!.GetValue<int>().Should().Be(1);
        (await kit.EventStatusAsync(ev)).Should().Be("UnderReview");

        // Scheduling before approval is refused.
        await EventKit.ShouldBeProblemAsync(await kit.ScheduleAsync(ev), HttpStatusCode.Conflict, "invalid-state");

        // Second approval: Approved.
        var second = await EventKit.JsonAsync(await kit.DecideAsync(request, "Approve", approver2));
        second["request"]!["status"]!.GetValue<string>().Should().Be("Approved");
        second["request"]!["closedAt"].Should().NotBeNull();
        (await kit.EventStatusAsync(ev)).Should().Be("Approved");

        // Managers confirm the venue and the equipment.
        (await kit.Venues.ConfirmAsync(prepared.ReservationId, await kit.VenueManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var allocation in prepared.AllocationIds)
        {
            (await kit.Resources.ConfirmAsync(allocation, await kit.ResourceManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Schedule: one transaction.
        var scheduled = await kit.ScheduleAsync(ev);
        scheduled.StatusCode.Should().Be(HttpStatusCode.OK, await scheduled.Content.ReadAsStringAsync());
        var schedule = await EventKit.JsonAsync(scheduled);
        schedule["status"]!.GetValue<string>().Should().Be("Scheduled");
        schedule["budgetStatus"]!.GetValue<string>().Should().Be("Locked");
        (await kit.EventStatusAsync(ev)).Should().Be("Scheduled");
        (await kit.CountAsync($"SELECT count(*) FROM event_budgets WHERE event_id = '{ev}' AND status = 'Locked' AND locked_at IS NOT NULL AND locked_by IS NOT NULL"))
            .Should().Be(1);
        (await kit.ReservationStatusAsync(prepared.ReservationId)).Should().Be("Confirmed");
        (await kit.CountAsync($"SELECT count(*) FROM resource_allocations WHERE event_id = '{ev}' AND status = 'Confirmed'"))
            .Should().Be(prepared.AllocationIds.Count);
        (await kit.BudgetAsync(ev))["planned"]!.GetValue<string>().Should().Be(planned, "nothing changed the budget along the way");

        // Publish and register.
        (await kit.Events.TransitionAsync(ev, "Published", organizer)).StatusCode.Should().Be(HttpStatusCode.OK);
        var attendee = await kit.Events.NewUserAsync("attendee");
        var registration = await kit.Events.RegisterAsync(ev, ticketType, attendee.Token);
        registration.StatusCode.Should().Be(HttpStatusCode.Created, await registration.Content.ReadAsStringAsync());

        // History: every step, in order.
        var history = await fixture.Database.WithDbAsync(async db =>
            (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                db.EventStatusHistory.Where(h => h.EventId == ev).OrderBy(h => h.ChangedAt).ThenBy(h => h.CreatedAt)))
            .Select(h => $"{h.FromStatus}->{h.ToStatus}").ToList());
        history.Should().Equal("->Draft", "Draft->UnderReview", "UnderReview->Approved", "Approved->Scheduled", "Scheduled->Published");

        // Audit.
        (await kit.AuditAsync("approval.requested", request)).Should().Be(1);
        (await kit.AuditAsync("approval.decided", request)).Should().Be(2);
        (await kit.AuditAsync("reservation.hold_extended", prepared.ReservationId)).Should().Be(1);
        (await kit.AuditAsync("reservation.confirmed", prepared.ReservationId)).Should().Be(1);
        (await kit.AuditAsync("event.scheduled", ev)).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE action = 'budget.locked' AND changes::text LIKE '%{ev}%'")).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE action = 'event.status_changed' AND entity_id = '{ev}'")).Should().Be(4);
        foreach (var allocation in prepared.AllocationIds)
        {
            (await kit.AuditAsync("allocation.hold_extended", allocation)).Should().Be(1);
            (await kit.AuditAsync("allocation.confirmed", allocation)).Should().Be(1);
        }

        // Outbox.
        (await kit.OutboxAsync("approval.requested", request)).Should().Be(1);
        (await kit.OutboxAsync("approval.decided", request)).Should().Be(2);
        (await kit.OutboxAsync("event.scheduled", ev)).Should().Be(1);
        (await kit.OutboxAsync("reservation.confirmed", prepared.ReservationId)).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE type = 'allocation.confirmed' AND payload::text LIKE '%{ev}%'"))
            .Should().Be(prepared.AllocationIds.Count);

        // Decisions are append-only rows, one per approver.
        (await kit.CountAsync($"SELECT count(*) FROM approval_decisions WHERE request_id = '{request}' AND decision = 'Approve'")).Should().Be(2);

        // After scheduling: the budget is locked, expenses are actuals and allowed.
        await EventKit.ShouldBeProblemAsync(await kit.AddItemAsync(ev, "Other", 1m, "1.00"), HttpStatusCode.Conflict, "budget-locked");
        var expense = await kit.ExpenseAsync(ev, "1250.50", budget["items"]!.AsArray()[0]!["id"]!.GetValue<Guid>());
        expense.StatusCode.Should().Be(HttpStatusCode.Created, await expense.Content.ReadAsStringAsync());
        var withExpense = await kit.BudgetAsync(ev);
        withExpense["actual"]!.GetValue<string>().Should().Be("1250.50");
        withExpense["expenseCount"]!.GetValue<int>().Should().Be(1);
        var expenses = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{ev}/expenses?page=1&pageSize=10", organizer));
        expenses["totalCount"]!.GetValue<int>().Should().Be(1);
    }
}
