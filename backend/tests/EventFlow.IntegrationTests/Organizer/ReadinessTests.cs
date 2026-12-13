using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Organizer;

/// <summary>
/// Phase 10 A1: GET /events/{id}/readiness agrees with the commands. The test walks one event down the manual path and,
/// at every step, compares what readiness says (each action's allowed flag and its reasons, each item's ok flag) with
/// what submit, schedule and publish actually do.
/// </summary>
public class ReadinessTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Readiness_matches_what_submit_schedule_and_publish_do_at_every_step()
    {
        var organizer = await kit.OrganizerAsync();
        var prepared = await kit.PreparedEventAsync(withBudget: false);
        var id = prepared.EventId;

        // 1. Draft with a venue and an equipment hold, no budget.
        var r = await ReadinessAsync(id, organizer);
        r["status"]!.GetValue<string>().Should().Be("Draft");
        Item(r, "dates")["ok"]!.GetValue<bool>().Should().BeTrue();
        Item(r, "venue-reservation")["ok"]!.GetValue<bool>().Should().BeTrue();
        Item(r, "venue-reservation")["expiresAt"].Should().NotBeNull("the hold countdown");
        Item(r, "budget")["ok"]!.GetValue<bool>().Should().BeFalse();
        ActionOf(r, "submit")["allowed"]!.GetValue<bool>().Should().BeFalse();
        Reasons(r, "submit").Should().Contain("The event needs a budget.");
        Actions(r).Should().BeEquivalentTo(["edit", "submit", "cancel", "delete"], "only the actions of a Draft event");
        await EventKit.ShouldBeProblemAsync(await kit.SubmitAsync(id), HttpStatusCode.Conflict, "not-ready-for-approval");

        // 2. A budget whose limit the planned total exceeds: a Blocking rule fails.
        (await kit.CreateBudgetAsync(id, "1.00")).StatusCode.Should().Be(HttpStatusCode.Created);
        Reasons(await ReadinessAsync(id, organizer), "submit").Should().Contain("The budget needs at least one item.");
        await EventKit.ShouldBeProblemAsync(await kit.SubmitAsync(id), HttpStatusCode.Conflict, "not-ready-for-approval");
        var keys = (await kit.SuggestionsAsync(id))["items"]!.AsArray().Select(s => s!["key"]!.GetValue<string>()).ToArray();
        (await kit.AcceptAsync(id, keys)).StatusCode.Should().Be(HttpStatusCode.OK);
        r = await ReadinessAsync(id, organizer);
        Item(r, "budget")["ok"]!.GetValue<bool>().Should().BeTrue();
        Item(r, "budget-rules")["ok"]!.GetValue<bool>().Should().BeFalse();
        ActionOf(r, "submit")["allowed"]!.GetValue<bool>().Should().BeFalse();
        await EventKit.ShouldBeProblemAsync(await kit.SubmitAsync(id), HttpStatusCode.Conflict, "not-ready-for-approval");

        // 3. Raise the limit: everything for submit passes, so submit succeeds.
        var etag = (await kit.GetBudgetAsync(id)).Headers.ETag!.Tag;
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}/budget", new { totalLimit = "1000000.00" },
            organizer, etag)).StatusCode.Should().Be(HttpStatusCode.OK);
        r = await ReadinessAsync(id, organizer);
        Item(r, "budget-rules")["ok"]!.GetValue<bool>().Should().BeTrue();
        Item(r, "approval-route")["ok"]!.GetValue<bool>().Should().BeTrue();
        ActionOf(r, "submit")["allowed"]!.GetValue<bool>().Should().BeTrue();
        Reasons(r, "submit").Should().BeEmpty();
        var request = await kit.SubmittedAsync(id);

        // 4. Under review: nothing to run; the approval item shows the request.
        r = await ReadinessAsync(id, organizer);
        Actions(r).Should().BeEmpty("an event under review is owned by the reviewers");
        Item(r, "approval")["ok"]!.GetValue<bool>().Should().BeFalse();
        Item(r, "approval")["detail"]!.GetValue<string>().Should().Contain("Pending");

        // 5. Approved, but the venue and the equipment are not confirmed: schedule is refused for exactly those reasons.
        (await kit.DecideAsync(request, "Approve", await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        r = await ReadinessAsync(id, organizer);
        Item(r, "approval")["ok"]!.GetValue<bool>().Should().BeTrue();
        Item(r, "venue-confirmed")["ok"]!.GetValue<bool>().Should().BeFalse();
        Item(r, "allocations")["ok"]!.GetValue<bool>().Should().BeFalse();
        Reasons(r, "schedule").Should().BeEquivalentTo(
            "The venue reservation is waiting for a venue manager to confirm it.",
            "The equipment allocation is waiting for a resource manager to confirm it.");
        await EventKit.ShouldBeProblemAsync(await kit.ScheduleAsync(id), HttpStatusCode.Conflict, "not-ready-to-schedule");

        (await kit.Venues.ConfirmAsync(prepared.ReservationId, await kit.VenueManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        r = await ReadinessAsync(id, organizer);
        Item(r, "venue-confirmed")["ok"]!.GetValue<bool>().Should().BeTrue();
        Reasons(r, "schedule").Should().Equal("The equipment allocation is waiting for a resource manager to confirm it.");
        await EventKit.ShouldBeProblemAsync(await kit.ScheduleAsync(id), HttpStatusCode.Conflict, "not-ready-to-schedule");

        foreach (var allocation in prepared.AllocationIds)
        {
            (await kit.Resources.ConfirmAsync(allocation, await kit.ResourceManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        r = await ReadinessAsync(id, organizer);
        ActionOf(r, "schedule")["allowed"]!.GetValue<bool>().Should().BeTrue();
        (await kit.ScheduleAsync(id)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Scheduled without ticket types: publish is refused, then allowed once one exists.
        r = await ReadinessAsync(id, organizer);
        Item(r, "ticket-types")["ok"]!.GetValue<bool>().Should().BeFalse();
        Reasons(r, "publish").Should().Equal("The event needs at least one ticket type.");
        await EventKit.ShouldBeProblemAsync(await kit.Events.TransitionAsync(id, "Published", organizer), HttpStatusCode.Conflict,
            "transition-guard-failed");
        await kit.Events.AddTicketTypeAsync(id, token: organizer);
        r = await ReadinessAsync(id, organizer);
        Item(r, "ticket-types")["ok"]!.GetValue<bool>().Should().BeTrue();
        ActionOf(r, "publish")["allowed"]!.GetValue<bool>().Should().BeTrue();
        (await kit.Events.TransitionAsync(id, "Published", organizer)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 7. Published, not yet over: complete is refused for the same reason the transition gives.
        r = await ReadinessAsync(id, organizer);
        ActionOf(r, "complete")["allowed"]!.GetValue<bool>().Should().BeFalse();
        Reasons(r, "complete").Should().Equal("The event can be completed only after it has ended.");
        await EventKit.ShouldBeProblemAsync(await kit.Events.TransitionAsync(id, "Completed", organizer), HttpStatusCode.Conflict,
            "transition-guard-failed");
        ActionOf(r, "cancel")["allowed"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Readiness_is_for_the_organizer_and_events_read_any_and_staff_get_no_actions()
    {
        var prepared = await kit.PreparedEventAsync(withEquipment: false);
        var url = $"/api/v1/events/{prepared.EventId}/readiness";

        var approver = await ReadinessAsync(prepared.EventId, await kit.ApproverAsync());
        approver["actions"]!.AsArray().Should().OnlyContain(a => !a!["allowed"]!.GetValue<bool>());
        Reasons(approver, "submit").Should().Equal("You do not have permission to make this change.");

        var otherOrganizer = await kit.Events.NewOrganizerAsync();
        (await AuthApi.GetAsync(kit.Client, url, otherOrganizer.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(kit.Client, url, await kit.Events.TokenAsync(EventKit.Attendee)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<JsonNode> ReadinessAsync(Guid eventId, string token)
    {
        var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{eventId}/readiness", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    private static JsonNode Item(JsonNode readiness, string key) =>
        readiness["items"]!.AsArray().Single(i => i!["key"]!.GetValue<string>() == key)!;

    private static JsonNode ActionOf(JsonNode readiness, string action) =>
        readiness["actions"]!.AsArray().Single(a => a!["action"]!.GetValue<string>() == action)!;

    private static List<string> Actions(JsonNode readiness) =>
        [.. readiness["actions"]!.AsArray().Select(a => a!["action"]!.GetValue<string>())];

    private static List<string> Reasons(JsonNode readiness, string action) =>
        [.. ActionOf(readiness, action)["reasons"]!.AsArray().Select(x => x!.GetValue<string>())];
}
