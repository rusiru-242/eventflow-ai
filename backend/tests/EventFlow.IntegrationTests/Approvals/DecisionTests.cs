using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 tests 6–7: separation of duties, overrides, Reject, RequestChanges and resubmission.</summary>
public class DecisionTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Nobody_decides_their_own_event_not_even_a_system_administrator_with_override()
    {
        var admin = await kit.AdminAsync();
        var prepared = await kit.PreparedEventAsync(token: admin, withEquipment: false);
        var request = await kit.SubmittedAsync(prepared.EventId, admin);

        await EventKit.ShouldBeProblemAsync(await kit.DecideAsync(request, "Approve", admin), HttpStatusCode.Forbidden, "self-approval");
        await EventKit.ShouldBeProblemAsync(await kit.DecideAsync(request, "Approve", admin, "Urgent, I am the admin", @override: true),
            HttpStatusCode.Forbidden, "self-approval");
        await EventKit.ShouldBeProblemAsync(await kit.DecideAsync(request, "Reject", admin, "No", @override: true),
            HttpStatusCode.Forbidden, "self-approval");
        (await kit.CountAsync($"SELECT count(*) FROM approval_decisions WHERE request_id = '{request}'")).Should().Be(0);

        // The admin's inbox never lists their own events, even with mine=false.
        var all = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/approvals?mine=false&pageSize=100", admin));
        all["items"]!.AsArray().Should().NotContain(i => i!["id"]!.GetValue<Guid>() == request);

        // Someone else may decide it.
        (await kit.DecideAsync(request, "Approve", await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("Approved");
    }

    [Fact]
    public async Task An_override_needs_the_permission_and_a_comment_completes_the_quorum_and_is_audited()
    {
        var prepared = await kit.PreparedEventAsync(withEquipment: false);
        var request = await kit.SubmittedAsync(prepared.EventId);
        var admin = await kit.AdminAsync();

        (await kit.DecideAsync(request, "Approve", admin, comment: null, @override: true)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.DecideAsync(request, "Approve", await kit.ApproverAsync(), "x", @override: true)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "approvers lack approvals.override");
        (await kit.DecideAsync(request, "Approve", await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var decided = await kit.DecideAsync(request, "Approve", admin, "Board approved by phone", @override: true);
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(decided))["decision"]!["isOverride"]!.GetValue<bool>().Should().BeTrue();
        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("Approved");
        (await kit.AuditAsync("approval.overridden", request)).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM approval_decisions WHERE request_id = '{request}' AND is_override")).Should().Be(1);
    }

    [Fact]
    public async Task Reject_closes_the_event_and_releases_the_venue_and_equipment()
    {
        var prepared = await kit.PreparedEventAsync();
        var request = await kit.SubmittedAsync(prepared.EventId);
        var approver = await kit.ApproverAsync();

        (await kit.DecideAsync(request, "Reject", approver)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a rejection needs a comment");
        var rejected = await kit.DecideAsync(request, "Reject", approver, "Too expensive for this quarter");
        rejected.StatusCode.Should().Be(HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync());

        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("Rejected");
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE id = '{request}' AND status = 'Rejected' AND closed_at IS NOT NULL"))
            .Should().Be(1);
        (await kit.ReservationStatusAsync(prepared.ReservationId)).Should().Be("Released");
        (await kit.CountAsync($"SELECT count(*) FROM resource_allocations WHERE event_id = '{prepared.EventId}' AND status = 'Released'"))
            .Should().Be(prepared.AllocationIds.Count);
        (await kit.OutboxAsync("reservation.released", prepared.ReservationId)).Should().Be(1);
        (await kit.OutboxAsync("approval.decided", request)).Should().Be(1);
        await EventKit.ShouldBeProblemAsync(await kit.DecideAsync(request, "Approve", await kit.Approver2Async()),
            HttpStatusCode.Conflict, "approval-closed");
        await EventKit.ShouldBeProblemAsync(await kit.SubmitAsync(prepared.EventId), HttpStatusCode.Conflict, "invalid-transition");
    }

    [Fact]
    public async Task RequestChanges_keeps_the_holds_and_resubmission_creates_a_new_request()
    {
        var prepared = await kit.PreparedEventAsync();
        var first = await kit.SubmittedAsync(prepared.EventId);

        var changes = await kit.DecideAsync(first, "RequestChanges", await kit.ApproverAsync(), "Add a contingency line");
        changes.StatusCode.Should().Be(HttpStatusCode.OK, await changes.Content.ReadAsStringAsync());
        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("ChangesRequested");
        (await kit.ReservationStatusAsync(prepared.ReservationId)).Should().Be("Held");
        (await kit.CountAsync($"SELECT count(*) FROM resource_allocations WHERE event_id = '{prepared.EventId}' AND status = 'Held'"))
            .Should().Be(prepared.AllocationIds.Count);

        // The organizer may edit the budget again, then resubmits.
        await kit.ItemAsync(prepared.EventId, "Other", 1m, "1000.00");
        var second = await kit.SubmittedAsync(prepared.EventId);
        second.Should().NotBe(first);
        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("UnderReview");
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE event_id = '{prepared.EventId}'")).Should().Be(2);
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE id = '{first}' AND status = 'ChangesRequested'")).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE id = '{second}' AND status = 'Pending'")).Should().Be(1);

        var history = await kit.CountAsync(
            $"SELECT count(*) FROM event_status_history WHERE event_id = '{prepared.EventId}' AND from_status = 'ChangesRequested' AND to_status = 'UnderReview'");
        history.Should().Be(1);
    }
}
