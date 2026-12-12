using System.Net;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Events;

/// <summary>§7 tests 11 and 14: signed QR tickets, check-in rules, parallel scans, and no secrets in logs or audit.</summary>
public class CheckInTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit kit = new(fixture);

    [Fact]
    public async Task A_valid_ticket_checks_in_once_and_returns_only_name_and_ticket_type()
    {
        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var payload = await PayloadAsync(ticketId, user.Token);
        payload.Should().StartWith("1.").And.NotContain(await CodeAsync(ticketId));

        var scan = await ScanAsync(eventId, payload, await kit.TokenAsync(EventKit.Organizer));
        scan.StatusCode.Should().Be(HttpStatusCode.OK, await scan.Content.ReadAsStringAsync());
        var body = await EventKit.JsonAsync(scan);
        body["displayName"]!.GetValue<string>().Should().Be("Test User");
        body.AsObject().Select(p => p.Key).Should().BeEquivalentTo(["ticketId", "displayName", "ticketTypeName", "checkedInAt"]);

        var again = await ScanAsync(eventId, payload, await kit.TokenAsync(EventKit.Organizer));
        await EventKit.ShouldBeProblemAsync(again, HttpStatusCode.Conflict, ProblemTypes.DuplicateCheckIn);
        (await EventKit.JsonAsync(again))["checkedInAt"].Should().NotBeNull();

        await fixture.Database.WithDbAsync(async db =>
        {
            (await db.Tickets.FindAsync(ticketId))!.Status.Should().Be(TicketStatus.Used);
            (await db.CheckIns.CountAsync(c => c.TicketId == ticketId)).Should().Be(1);
        });
    }

    [Fact]
    public async Task Tampered_foreign_and_garbage_payloads_are_rejected()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var payload = await PayloadAsync(ticketId, user.Token);

        var parts = payload.Split('.');
        var mac = parts[3].ToCharArray();
        mac[5] = mac[5] == 'A' ? 'B' : 'A';
        var tampered = string.Join('.', parts[0], parts[1], parts[2], new string(mac));
        await EventKit.ShouldBeProblemAsync(await ScanAsync(eventId, tampered, organizer), HttpStatusCode.UnprocessableEntity, ProblemTypes.InvalidTicket);

        // Claiming another event in the payload breaks the signature.
        var (otherEvent, _) = await kit.PublishedEventAsync(startsIn: TimeSpan.FromHours(1));
        var otherId = Convert.ToBase64String(otherEvent.ToByteArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var relabelled = string.Join('.', parts[0], parts[1], otherId, parts[3]);
        await EventKit.ShouldBeProblemAsync(await ScanAsync(otherEvent, relabelled, organizer), HttpStatusCode.UnprocessableEntity, ProblemTypes.InvalidTicket);

        // A genuine ticket shown at the wrong event.
        await EventKit.ShouldBeProblemAsync(await ScanAsync(otherEvent, payload, organizer), HttpStatusCode.UnprocessableEntity, ProblemTypes.WrongEvent);

        foreach (var garbage in new[] { "hello", "1.a.b.c", "2." + string.Join('.', parts[1..]), payload + "x" })
        {
            await EventKit.ShouldBeProblemAsync(await ScanAsync(eventId, garbage, organizer), HttpStatusCode.UnprocessableEntity, ProblemTypes.InvalidTicket);
        }

        await fixture.Database.WithDbAsync(async db => (await db.Tickets.FindAsync(ticketId))!.Status.Should().Be(TicketStatus.Valid));
    }

    [Fact]
    public async Task Cancelled_tickets_and_scans_outside_the_window_are_refused()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);

        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var payload = await PayloadAsync(ticketId, user.Token);
        var registrationId = await fixture.Database.WithDbAsync(async db => (await db.Tickets.FindAsync(ticketId))!.RegistrationId);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{registrationId}", null, user.Token)).EnsureSuccessStatusCode();
        await EventKit.ShouldBeProblemAsync(await ScanAsync(eventId, payload, organizer), HttpStatusCode.Conflict, ProblemTypes.TicketNotValid);
        await EventKit.ShouldBeProblemAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/tickets/{ticketId}/qr", user.Token),
            HttpStatusCode.Conflict, ProblemTypes.TicketNotValid);

        var (early, earlyTicket, earlyUser) = await TicketAsync(startsIn: TimeSpan.FromDays(3));
        await EventKit.ShouldBeProblemAsync(await ScanAsync(early, await PayloadAsync(earlyTicket, earlyUser.Token), organizer),
            HttpStatusCode.Conflict, ProblemTypes.CheckInWindowClosed);

        var (ended, endedTicket, endedUser) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var endedPayload = await PayloadAsync(endedTicket, endedUser.Token);
        await fixture.Database.ExecuteAsync(
            $"UPDATE events SET starts_at = now() - interval '5 hours', ends_at = now() - interval '1 hour' WHERE id = '{ended}'");
        await EventKit.ShouldBeProblemAsync(await ScanAsync(ended, endedPayload, organizer), HttpStatusCode.Conflict, ProblemTypes.CheckInWindowClosed);
    }

    [Fact]
    public async Task Twenty_parallel_scans_of_one_ticket_admit_exactly_one()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        for (var round = 0; round < 5; round++)
        {
            var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
            var payload = await PayloadAsync(ticketId, user.Token);
            var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => ScanAsync(eventId, payload, organizer)));

            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, $"round {round}");
            foreach (var other in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
            {
                await EventKit.ShouldBeProblemAsync(other, HttpStatusCode.Conflict, ProblemTypes.DuplicateCheckIn);
            }

            await fixture.Database.WithDbAsync(async db => (await db.CheckIns.CountAsync(c => c.TicketId == ticketId)).Should().Be(1));
        }
    }

    [Fact]
    public async Task Only_the_ticket_owner_gets_the_qr_and_only_door_staff_scan()
    {
        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var stranger = await kit.NewUserAsync();
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/tickets/{ticketId}/qr", stranger.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/tickets/{ticketId}/qr", await kit.TokenAsync(EventKit.Organizer)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "even the organizer cannot fetch an attendee's QR");

        var qr = await AuthApi.GetAsync(kit.Client, $"/api/v1/tickets/{ticketId}/qr", user.Token);
        qr.Headers.CacheControl!.NoStore.Should().BeTrue();
        var payload = (await EventKit.JsonAsync(qr))["payload"]!.GetValue<string>();

        (await ScanAsync(eventId, payload, user.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ScanAsync(eventId, payload, await kit.TokenAsync(EventKit.Approver))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ScanAsync(eventId, payload, (await kit.NewOrganizerAsync()).Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Documents current behaviour: checkin.perform_any lets a VenueManager scan at any event.
    /// TODO(Phase 06): restrict to events at venues the manager runs; this test must change then.
    /// </summary>
    [Fact]
    public async Task A_venue_manager_scans_only_at_events_with_a_confirmed_reservation_at_their_venue()
    {
        var venues = new Venues.VenueKit(fixture);
        var (managerA, managerAId) = await venues.NewVenueManagerAsync();
        var (managerB, managerBId) = await venues.NewVenueManagerAsync();
        var venueA = (await venues.CreateVenueAsync(managerId: managerAId))["id"]!.GetValue<Guid>();
        await venues.CreateVenueAsync(managerId: managerBId);

        // Confirmed at A's venue: A may scan, B may not (404, like an unknown event), the admin always may.
        var confirmed = await ScopedTicketAsync(venues, venueA, confirm: true);
        (await ScanAsync(confirmed.EventId, await PayloadAsync(confirmed.TicketId, confirmed.User.Token), managerB))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var scan = await ScanAsync(confirmed.EventId, await PayloadAsync(confirmed.TicketId, confirmed.User.Token), managerA);
        scan.StatusCode.Should().Be(HttpStatusCode.OK, await scan.Content.ReadAsStringAsync());

        // Only held (not confirmed) at another of A's venues: A may not scan.
        var venueA2 = (await venues.CreateVenueAsync(managerId: managerAId))["id"]!.GetValue<Guid>();
        var held = await ScopedTicketAsync(venues, venueA2, confirm: false);
        (await ScanAsync(held.EventId, await PayloadAsync(held.TicketId, held.User.Token), managerA))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // No reservation at all: venue managers get 404, the admin and the organizer scan.
        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var payload = await PayloadAsync(ticketId, user.Token);
        (await ScanAsync(eventId, payload, await kit.TokenAsync(EventKit.VenueManager))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ScanAsync(eventId, payload, await kit.TokenAsync(EventKit.Admin))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_venue_manager_scans_at_unassigned_venues_they_may_manage()
    {
        var venues = new Venues.VenueKit(fixture);
        var (manager, _) = await venues.NewVenueManagerAsync();
        var unassigned = (await venues.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var ticket = await ScopedTicketAsync(venues, unassigned, confirm: true);
        var scan = await ScanAsync(ticket.EventId, await PayloadAsync(ticket.TicketId, ticket.User.Token), manager);
        scan.StatusCode.Should().Be(HttpStatusCode.OK, await scan.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Every_scan_is_audited_without_the_payload_and_no_secret_reaches_logs_or_audit()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var (eventId, ticketId, user) = await TicketAsync(startsIn: TimeSpan.FromHours(1));
        var payload = await PayloadAsync(ticketId, user.Token);
        await ScanAsync(eventId, "garbage-payload-xyz", organizer);
        (await ScanAsync(eventId, payload, organizer)).EnsureSuccessStatusCode();
        await ScanAsync(eventId, payload, organizer);

        var code = await CodeAsync(ticketId);
        var outcomes = (await fixture.Database.WithDbAsync(db => db.AuditLogs
            .Where(a => a.Action == "checkin.scan").Select(a => a.Changes).ToListAsync())).Where(c => c.Contains(eventId.ToString())).ToList();
        outcomes.Should().HaveCount(3);
        outcomes.Should().Contain(c => c.Contains("\"invalid\"")).And.Contain(c => c.Contains("\"accepted\"")).And.Contain(c => c.Contains("\"duplicate\""));

        var mac = payload.Split('.')[3];
        var secrets = new[] { code, payload, mac, fixture.Factory.QrSigningKey, "garbage-payload-xyz" };
        var allAudit = await fixture.Database.WithDbAsync(db => db.AuditLogs.Select(a => a.Changes).ToListAsync());
        var allOutbox = await fixture.Database.WithDbAsync(db => db.OutboxMessages.Select(o => o.Payload).ToListAsync());
        foreach (var secret in secrets)
        {
            allAudit.Should().NotContain(c => c.Contains(secret), "audit_logs must not hold ticket codes, payloads or keys");
            allOutbox.Should().NotContain(c => c.Contains(secret));
            fixture.Logs.Lines.Should().NotContain(l => l.Contains(secret, StringComparison.Ordinal), "logs must not hold ticket codes, payloads or keys");
        }
    }

    private async Task<(Guid EventId, Guid TicketId, (string Email, string Token, Guid Id) User)> TicketAsync(TimeSpan startsIn)
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(startsIn: startsIn);
        var user = await kit.NewUserAsync();
        var registration = await EventKit.JsonAsync(await kit.RegisterAsync(eventId, ticketTypeId, user.Token));
        return (eventId, registration["ticketId"]!.GetValue<Guid>(), user);
    }

    /// <summary>A published event starting in an hour, held (and optionally confirmed) at <paramref name="venueId"/>, with one ticket.</summary>
    private async Task<(Guid EventId, Guid TicketId, (string Email, string Token, Guid Id) User)> ScopedTicketAsync(
        Venues.VenueKit venues, Guid venueId, bool confirm)
    {
        var ev = await venues.DraftEventAsync(startsIn: TimeSpan.FromHours(1));
        var ticketType = await kit.AddTicketTypeAsync(ev.Id);
        var hold = await venues.HoldAsync(ev.Id, venueId, ev.StartsAt.AddMinutes(-30), ev.EndsAt.AddMinutes(30));
        hold.StatusCode.Should().Be(HttpStatusCode.Created, await hold.Content.ReadAsStringAsync());
        if (confirm)
        {
            var confirmed = await venues.ConfirmAsync((await EventKit.JsonAsync(hold))["id"]!.GetValue<Guid>());
            confirmed.StatusCode.Should().Be(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        }

        await kit.MoveInternallyAsync(ev.Id, EventFlow.Domain.Events.EventStatus.Scheduled);
        (await kit.TransitionAsync(ev.Id, "Published", await kit.TokenAsync(EventKit.Organizer))).EnsureSuccessStatusCode();
        var user = await kit.NewUserAsync();
        var registration = await EventKit.JsonAsync(await kit.RegisterAsync(ev.Id, ticketType["id"]!.GetValue<Guid>(), user.Token));
        return (ev.Id, registration["ticketId"]!.GetValue<Guid>(), user);
    }

    private async Task<string> PayloadAsync(Guid ticketId, string token)
    {
        var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/tickets/{ticketId}/qr", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["payload"]!.GetValue<string>();
    }

    private Task<string> CodeAsync(Guid ticketId) =>
        fixture.Database.WithDbAsync(async db => (await db.Tickets.FindAsync(ticketId))!.Code);

    private Task<HttpResponseMessage> ScanAsync(Guid eventId, string payload, string token) =>
        AuthApi.PostAsync(kit.Client, "/api/v1/checkins/scan", new { eventId, payload, deviceInfo = "test-scanner" }, token);
}
