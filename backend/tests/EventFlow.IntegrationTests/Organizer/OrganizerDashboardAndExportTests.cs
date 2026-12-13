using System.Net;
using System.Text;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Organizer;

/// <summary>Phase 10 A1: the organizer dashboard (a seeded scenario of one organizer) and the attendee CSV export.</summary>
public class OrganizerDashboardAndExportTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task The_dashboard_counts_the_callers_events_and_lists_what_needs_doing()
    {
        // A fresh organizer, so only this scenario's events count.
        var (_, token, _) = await kit.Events.NewOrganizerAsync();

        var draft = await kit.PreparedEventAsync(withEquipment: false, token: token);                 // Draft, hold expiring soon
        await fixture.Database.ExecuteAsync(
            $"UPDATE venue_reservations SET hold_expires_at = now() + interval '5 hours' WHERE id = '{draft.ReservationId}'");

        var underReview = await kit.PreparedEventAsync(withEquipment: false, token: token);
        await kit.SubmittedAsync(underReview.EventId, token);                                          // UnderReview

        var waiting = await kit.PreparedEventAsync(withEquipment: true, token: token);
        var waitingRequest = await kit.SubmittedAsync(waiting.EventId, token);
        (await kit.DecideAsync(waitingRequest, "Approve", await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK); // Approved, unconfirmed

        var ready = await kit.PreparedEventAsync(withEquipment: false, token: token);
        var readyRequest = await kit.SubmittedAsync(ready.EventId, token);
        (await kit.DecideAsync(readyRequest, "Approve", await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.Venues.ConfirmAsync(ready.ReservationId, await kit.VenueManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK); // ready to schedule

        var (published, ticketType) = await kit.Events.PublishedEventAsync(capacity: 20, token: token);  // Published with 2 registrations
        foreach (var prefix in new[] { "dash-a", "dash-b" })
        {
            var attendee = await kit.Events.NewUserAsync(prefix);
            (await kit.Events.RegisterAsync(published, ticketType, attendee.Token)).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var response = await AuthApi.GetAsync(kit.Client, "/api/v1/organizer/dashboard", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var dashboard = await EventKit.JsonAsync(response);

        dashboard["totalEvents"]!.GetValue<int>().Should().Be(5);
        dashboard["eventsByStatus"]!.AsArray().ToDictionary(s => s!["status"]!.GetValue<string>(), s => s!["count"]!.GetValue<int>())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["Draft"] = 1, ["UnderReview"] = 1, ["Approved"] = 2, ["Published"] = 1 });

        var actions = dashboard["pendingActions"]!.AsArray()
            .Select(a => (Kind: a!["kind"]!.GetValue<string>(), Event: a["eventId"]!.GetValue<Guid>(), Link: a["link"]!.GetValue<string>()))
            .ToList();
        actions.Should().Contain(("hold-expiring", draft.EventId, $"/organizer/events/{draft.EventId}/venues"));
        actions.Should().Contain(("awaiting-approval", underReview.EventId, $"/organizer/events/{underReview.EventId}/approvals"));
        actions.Should().Contain(("awaiting-confirmations", waiting.EventId, $"/organizer/events/{waiting.EventId}"));
        actions.Should().Contain(("ready-to-schedule", ready.EventId, $"/organizer/events/{ready.EventId}"));
        actions.Should().NotContain(a => a.Event == published, "a published event with nothing to do is not an action");

        // "Ready to schedule" is a promise the API keeps.
        (await kit.ScheduleAsync(ready.EventId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var upcoming = dashboard["upcoming"]!.AsArray();
        upcoming.Should().ContainSingle();
        upcoming[0]!["id"]!.GetValue<Guid>().Should().Be(published);
        upcoming[0]!["registered"]!.GetValue<int>().Should().Be(2);
        upcoming[0]!["capacity"]!.GetValue<int>().Should().Be(20);
        dashboard["registrations"]!["registered"]!.GetValue<int>().Should().Be(2);
        dashboard["registrations"]!["byEvent"]!.AsArray().Should().ContainSingle();

        // Other organizers' events never show up, and the dashboard needs events.read_own.
        var other = await kit.Events.NewOrganizerAsync();
        (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/organizer/dashboard", other.Token)))["totalEvents"]!
            .GetValue<int>().Should().Be(0);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/organizer/dashboard", await kit.Events.TokenAsync(EventKit.Attendee)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_export_is_a_csv_without_emails_for_the_organizer_and_with_them_for_attendees_read_any()
    {
        var organizer = await kit.OrganizerAsync();
        var (eventId, ticketType) = await kit.Events.PublishedEventAsync(capacity: 10);
        var plain = await kit.Events.NewUserAsync("export-plain");
        var tricky = await kit.Events.NewUserAsync("export-formula");
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Put, "/api/v1/me/profile",
            new { firstName = "=HYPERLINK(\"x\")", lastName = "Smith, Jr", timeZone = "Asia/Colombo" }, tricky.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await kit.Events.RegisterAsync(eventId, ticketType, plain.Token)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await kit.Events.RegisterAsync(eventId, ticketType, tricky.Token)).StatusCode.Should().Be(HttpStatusCode.Created);
        var url = $"/api/v1/events/{eventId}/attendees/export";

        var own = await AuthApi.GetAsync(kit.Client, url, organizer);
        own.StatusCode.Should().Be(HttpStatusCode.OK, await own.Content.ReadAsStringAsync());
        own.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        own.Content.Headers.ContentDisposition!.FileNameStar.Should().StartWith("attendees-");
        var bytes = await own.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble(), "a BOM so spreadsheets read UTF-8");
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Name,Ticket type,Status,Registered at (UTC),Checked in at (UTC)");
        lines.Should().HaveCount(3);
        string.Join('\n', lines).Should().NotContain(plain.Email).And.NotContain(tricky.Email).And.NotContain("@", "no e-mail addresses");
        lines.Should().Contain(l => l.StartsWith("\"'=HYPERLINK(\"\"x\"\") Smith, Jr\",", StringComparison.Ordinal),
            "a formula is neutralized and a comma is quoted");
        (await kit.AuditAsync("attendees.exported", eventId)).Should().Be(1);
        (await kit.CountAsync($"SELECT count(*) FROM audit_logs WHERE action = 'attendees.exported' AND entity_id = '{eventId}' AND changes->>'includesEmail' = 'false'"))
            .Should().Be(1);

        var staff = await AuthApi.GetAsync(kit.Client, url, await kit.AdminAsync());
        staff.StatusCode.Should().Be(HttpStatusCode.OK);
        var staffCsv = Encoding.UTF8.GetString((await staff.Content.ReadAsByteArrayAsync())[3..]);
        staffCsv.Should().StartWith("Name,Email,Ticket type").And.Contain(plain.Email);
        (await kit.AuditAsync("attendees.exported", eventId)).Should().Be(2);

        var otherOrganizer = await kit.Events.NewOrganizerAsync();
        (await AuthApi.GetAsync(kit.Client, url, otherOrganizer.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(kit.Client, url, plain.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_export_is_rate_limited()
    {
        await using var limited = fixture.CreateFactory(s => s["RateLimiting:AttendeeExportsPerMinute"] = "2");
        var client = fixture.Client(limited);
        var token = (await AuthApi.LoginAsync(client, EventKit.Organizer, fixture.DemoPassword)).AccessToken;
        var (eventId, _) = await kit.Events.PublishedEventAsync();
        var url = $"/api/v1/events/{eventId}/attendees/export";

        (await AuthApi.GetAsync(client, url, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.GetAsync(client, url, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var third = await AuthApi.GetAsync(client, url, token);
        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        third.Headers.RetryAfter.Should().NotBeNull();
    }
}
