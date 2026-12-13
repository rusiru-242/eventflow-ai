using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 test 9: scheduling refuses pending confirmations, is atomic, and a second call is 409 invalid-state.</summary>
public class ScheduleTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Schedule_lists_pending_confirmations_until_the_managers_confirm()
    {
        var prepared = await kit.PreparedEventAsync();
        var request = await kit.SubmittedAsync(prepared.EventId);
        (await kit.DecideAsync(request, "Approve", await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK);

        var refused = await kit.ScheduleAsync(prepared.EventId);
        await EventKit.ShouldBeProblemAsync(refused, HttpStatusCode.Conflict, "not-ready-to-schedule");
        var pending = (await EventKit.JsonAsync(refused))["pending"]!.AsArray();
        pending.Select(p => p!["kind"]!.GetValue<string>()).Should().BeEquivalentTo(
            new[] { "reservation" }.Concat(prepared.AllocationIds.Select(_ => "allocation")));

        (await kit.Venues.ConfirmAsync(prepared.ReservationId, await kit.VenueManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        var stillPending = await kit.ScheduleAsync(prepared.EventId);
        await EventKit.ShouldBeProblemAsync(stillPending, HttpStatusCode.Conflict, "not-ready-to-schedule");
        (await EventKit.JsonAsync(stillPending))["pending"]!.AsArray().Should().OnlyContain(p => p!["kind"]!.GetValue<string>() == "allocation");

        foreach (var allocation in prepared.AllocationIds)
        {
            (await kit.Resources.ConfirmAsync(allocation, await kit.ResourceManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await kit.ScheduleAsync(prepared.EventId)).StatusCode.Should().Be(HttpStatusCode.OK);
        await EventKit.ShouldBeProblemAsync(await kit.ScheduleAsync(prepared.EventId), HttpStatusCode.Conflict, "invalid-state");
        (await kit.OutboxAsync("event.scheduled", prepared.EventId)).Should().Be(1, "the second call changed nothing");
        (await kit.CountAsync($"SELECT count(*) FROM event_status_history WHERE event_id = '{prepared.EventId}' AND to_status = 'Scheduled'"))
            .Should().Be(1);
    }

    [Fact]
    public async Task A_failure_after_the_budget_is_locked_rolls_everything_back()
    {
        var prepared = await kit.PreparedEventAsync();
        await kit.ApprovedAndConfirmedAsync(prepared);
        var ev = prepared.EventId;

        // Inject a failure at the event update, which runs after the budget row was locked and written.
        await fixture.Database.ExecuteAsync(
            $$"""
              CREATE FUNCTION test_fail_schedule() RETURNS trigger LANGUAGE plpgsql AS $f$
              BEGIN RAISE EXCEPTION 'injected failure'; END $f$;
              CREATE TRIGGER test_fail_schedule BEFORE UPDATE ON events FOR EACH ROW
                WHEN (NEW.id = '{{ev}}' AND NEW.status = 'Scheduled') EXECUTE FUNCTION test_fail_schedule();
              """);
        try
        {
            var failed = await kit.ScheduleAsync(ev);
            failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }
        finally
        {
            await fixture.Database.ExecuteAsync("DROP TRIGGER test_fail_schedule ON events; DROP FUNCTION test_fail_schedule();");
        }

        (await kit.EventStatusAsync(ev)).Should().Be("Approved");
        (await kit.CountAsync($"SELECT count(*) FROM event_budgets WHERE event_id = '{ev}' AND status = 'Draft' AND locked_at IS NULL AND locked_by IS NULL"))
            .Should().Be(1, "the budget lock was rolled back");
        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE action = 'budget.locked' AND changes::text LIKE '%{ev}%'")).Should().Be(0);
        (await kit.OutboxAsync("event.scheduled", ev)).Should().Be(0);
        (await kit.CountAsync($"SELECT count(*) FROM event_status_history WHERE event_id = '{ev}' AND to_status = 'Scheduled'")).Should().Be(0);
        (await kit.ReservationStatusAsync(prepared.ReservationId)).Should().Be("Confirmed");

        // Without the failure it goes through.
        (await kit.ScheduleAsync(ev)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.EventStatusAsync(ev)).Should().Be("Scheduled");
    }
}
