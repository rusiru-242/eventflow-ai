using System.Net;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>Phase 09 A4: notifications and preferences ownership, the contact form, organizer approvals and the dashboard.</summary>
public class NotificationEndpointTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly NotificationKit kit = new(fixture);
    private readonly EventKit events = new(fixture);

    [Fact]
    public async Task Users_see_and_change_only_their_own_notifications()
    {
        var alice = await events.NewUserAsync("alice");
        var bob = await events.NewUserAsync("bob");
        await kit.RegistrationCancelledAsync(alice.Id);
        await kit.RegistrationCancelledAsync(alice.Id);
        await kit.RegistrationCancelledAsync(bob.Id);
        await NotificationKit.RunDispatcherAsync(fixture.Factory);

        var aliceList = await JsonAsync("/api/v1/notifications", alice.Token);
        aliceList["totalCount"]!.GetValue<int>().Should().Be(2);
        var aliceId = aliceList["items"]![0]!["id"]!.GetValue<Guid>();
        (await JsonAsync("/api/v1/notifications", bob.Token))["totalCount"]!.GetValue<int>().Should().Be(1);

        // Another user's notification does not exist for Bob.
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(events.Client, $"/api/v1/notifications/{aliceId}/read", new { }, bob.Token), HttpStatusCode.NotFound, "not-found");
        var bobAll = await EventKit.JsonAsync(await AuthApi.PostAsync(events.Client, "/api/v1/notifications/read-all", new { }, bob.Token));
        bobAll["marked"]!.GetValue<int>().Should().Be(1);
        bobAll["unread"]!.GetValue<int>().Should().Be(0);
        (await JsonAsync("/api/v1/notifications/unread-count", alice.Token))["unread"]!.GetValue<int>().Should().Be(2, "Bob's read-all touched only Bob's");

        (await AuthApi.PostAsync(events.Client, $"/api/v1/notifications/{aliceId}/read", new { }, alice.Token)).EnsureSuccessStatusCode();
        (await AuthApi.PostAsync(events.Client, $"/api/v1/notifications/{aliceId}/read", new { }, alice.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK, "marking read is idempotent");
        (await JsonAsync("/api/v1/notifications?unread=true", alice.Token))["totalCount"]!.GetValue<int>().Should().Be(1);
        (await JsonAsync("/api/v1/notifications/unread-count", alice.Token))["unread"]!.GetValue<int>().Should().Be(1);

        (await AuthApi.GetAsync(events.Client, "/api/v1/notifications", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Preferences_show_defaults_and_reject_unknown_types()
    {
        var user = await events.NewUserAsync("prefs");
        var initial = await JsonAsync("/api/v1/me/notification-preferences", user.Token);
        var items = initial["items"]!.AsArray();
        items.Should().OnlyContain(i => i!["isDefault"]!.GetValue<bool>());
        Item(items, "Email", "registration.cancelled")!["enabled"]!.GetValue<bool>().Should().BeTrue();
        Item(items, "InApp", "registration.promoted")!["enabled"]!.GetValue<bool>().Should().BeTrue();

        var put = await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Email", type = "registration.promoted", enabled = false } } }, user.Token);
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());
        var changed = Item((await EventKit.JsonAsync(put))["items"]!.AsArray(), "Email", "registration.promoted")!;
        changed["enabled"]!.GetValue<bool>().Should().BeFalse();
        changed["isDefault"]!.GetValue<bool>().Should().BeFalse();

        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Email", type = "notification.email", enabled = true } } }, user.Token))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = Array.Empty<object>() }, user.Token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static readonly string[] AttendeeTypes = ["event.cancelled", "registration.cancelled", "registration.promoted"];

    private static readonly string[] OrganizerTypes =
    [
        "reservation.confirmed", "reservation.released", "reservation.expired", "reservation.cancelled",
        "allocation.confirmed", "allocation.released", "allocation.expired", "approval.decided", "event.scheduled", "resource.shortage_detected", "ai.proposal_ready", "ai.proposal_invalid", "ai.venue_shortlist_ready", "ai.resource_proposal_ready", "ai.budget_advice_ready", "ai.run_failed",
    ];

    public static TheoryData<string, string[]> TypesByRole() => new()
    {
        { EventKit.Attendee, [] },
        { EventKit.Organizer, OrganizerTypes },
        { EventKit.VenueManager, ["reservation.held"] },
        { EventKit.ResourceManager, ["allocation.held", "resource.shortage_detected"] },
        { EventKit.Approver, ["approval.requested", "approval.reminder", "ai.proposal_ready"] },
        { EventKit.Admin, [.. OrganizerTypes, "reservation.held", "allocation.held", "approval.requested", "approval.reminder"] },
    };

    [Theory]
    [MemberData(nameof(TypesByRole))]
    public async Task Preferences_list_only_the_types_the_users_permissions_can_receive(string email, string[] extraTypes)
    {
        var token = await events.TokenAsync(email);
        var preferences = await JsonAsync("/api/v1/me/notification-preferences", token);

        var types = preferences["types"]!.AsArray().Select(t => t!.GetValue<string>()).ToList();
        types.Should().BeEquivalentTo([.. AttendeeTypes, .. extraTypes], "attendee types for everyone, the others by permission");
        preferences["items"]!.AsArray().Select(i => i!["type"]!.GetValue<string>()).Where(t => t != "*")
            .Should().OnlyContain(t => types.Contains(t));
    }

    [Fact]
    public async Task Preferences_reject_a_type_the_user_cannot_receive()
    {
        var attendee = await events.NewUserAsync("prefs-staff-type");
        var refused = await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Email", type = "approval.requested", enabled = true } } }, attendee.Token);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("does not apply to your account");

        // The channel wildcard stays available to everyone.
        (await AuthApi.SendAsync(events.Client, HttpMethod.Put, "/api/v1/me/notification-preferences",
            new { items = new[] { new { channel = "Email", type = "*", enabled = false } } }, attendee.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_contact_form_is_anonymous_drops_honeypot_submissions_and_is_rate_limited()
    {
        await using var limited = fixture.CreateFactory(s => s["RateLimiting:ContactPerMinute"] = "3");
        var client = fixture.Client(limited);
        var subject = $"Question {Guid.NewGuid():N}";
        object Body(string? website = null) => new { name = "Visitor", email = "visitor@example.test", subject, message = "When is the next event?", website };

        var real = await AuthApi.PostAsync(client, "/api/v1/contact", Body());
        real.StatusCode.Should().Be(HttpStatusCode.Accepted, await real.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(real))["status"]!.GetValue<string>().Should().Be("received");

        var bot = await AuthApi.PostAsync(client, "/api/v1/contact", Body(website: "https://spam.example"));
        bot.StatusCode.Should().Be(HttpStatusCode.Accepted, "a bot learns nothing from the answer");
        (await kit.CountAsync($"SELECT count(*) FROM contact_messages WHERE subject = '{subject}'")).Should().Be(1, "the honeypot one is dropped");

        (await AuthApi.PostAsync(client, "/api/v1/contact", new { name = "", email = "nope", subject, message = "" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var fourth = await AuthApi.PostAsync(client, "/api/v1/contact", Body());
        fourth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "3 a minute per IP");
        fourth.Headers.RetryAfter.Should().NotBeNull();
    }

    [Fact]
    public async Task Organizers_see_the_approvals_of_their_own_events_only()
    {
        var approvals = new ApprovalKit(fixture);
        var prepared = await approvals.PreparedEventAsync(withEquipment: false);
        var request = await approvals.SubmittedAsync(prepared.EventId);
        (await approvals.DecideAsync(request, "RequestChanges", await approvals.ApproverAsync(), comment: "Add a security line")).EnsureSuccessStatusCode();

        var url = $"/api/v1/events/{prepared.EventId}/approvals";
        var own = await JsonAsync(url, await approvals.OrganizerAsync());
        own.AsArray().Should().HaveCount(1);
        own[0]!["request"]!["id"]!.GetValue<Guid>().Should().Be(request);
        own[0]!["request"]!["status"]!.GetValue<string>().Should().Be("ChangesRequested");
        own[0]!["decisions"]!.AsArray().Should().ContainSingle()
            .Which!["comment"]!.GetValue<string>().Should().Be("Add a security line");

        (await JsonAsync(url, await approvals.AdminAsync())).AsArray().Should().HaveCount(1, "events.read_any");
        var other = await events.NewOrganizerAsync();
        await EventKit.ShouldBeProblemAsync(await AuthApi.GetAsync(events.Client, url, other.Token), HttpStatusCode.NotFound, "not-found");
        (await AuthApi.GetAsync(events.Client, url, (await events.NewUserAsync()).Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(events.Client, $"/api/v1/events/{Guid.NewGuid()}/approvals", await approvals.OrganizerAsync()))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_dashboard_counts_the_callers_registrations_tickets_waitlist_and_notifications()
    {
        var user = await events.NewUserAsync("dash");
        var other = await events.NewUserAsync("other");
        var (first, firstType) = await events.PublishedEventAsync(startsIn: TimeSpan.FromDays(20));
        var (second, secondType) = await events.PublishedEventAsync(startsIn: TimeSpan.FromDays(5));
        var (full, fullType) = await events.PublishedEventAsync(capacity: 1);
        (await events.RegisterAsync(first, firstType, user.Token)).EnsureSuccessStatusCode();
        var cancelled = await EventKit.JsonAsync(await events.RegisterAsync(second, secondType, user.Token));
        (await events.RegisterAsync(full, fullType, other.Token)).EnsureSuccessStatusCode();
        (await events.JoinWaitlistAsync(full, fullType, user.Token)).EnsureSuccessStatusCode();
        await kit.RegistrationCancelledAsync(user.Id);
        await kit.RegistrationCancelledAsync(other.Id);
        await NotificationKit.RunDispatcherAsync(fixture.Factory);

        var dashboard = await JsonAsync("/api/v1/me/dashboard", user.Token);
        dashboard["upcomingRegistrations"]!.GetValue<int>().Should().Be(2);
        dashboard["validTickets"]!.GetValue<int>().Should().Be(2);
        dashboard["waitlistEntries"]!.GetValue<int>().Should().Be(1);
        dashboard["unreadNotifications"]!.GetValue<int>().Should().Be(1, "only the caller's");
        dashboard["recentNotifications"]!.AsArray().Should().HaveCount(1);
        var next = dashboard["nextRegistrations"]!.AsArray();
        next.Select(r => r!["event"]!["id"]!.GetValue<Guid>()).Should().Equal(second, first);

        (await AuthApi.SendAsync(events.Client, HttpMethod.Delete, $"/api/v1/registrations/{cancelled["id"]!.GetValue<Guid>()}", null, user.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await JsonAsync("/api/v1/me/dashboard", user.Token);
        after["upcomingRegistrations"]!.GetValue<int>().Should().Be(1);
        after["validTickets"]!.GetValue<int>().Should().Be(1);
    }

    private async Task<System.Text.Json.Nodes.JsonNode> JsonAsync(string url, string token)
    {
        var response = await AuthApi.GetAsync(events.Client, url, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    private static System.Text.Json.Nodes.JsonNode? Item(System.Text.Json.Nodes.JsonArray items, string channel, string type) =>
        items.Single(i => i!["channel"]!.GetValue<string>() == channel && i["type"]!.GetValue<string>() == type);
}
