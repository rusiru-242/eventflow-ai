using System.Net;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Infrastructure.Platform;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Events;

/// <summary>§7 tests 7, 8, 10, 12, 13: registrations, idempotency, the waitlist, cancellation and attendee lists.</summary>
public class RegistrationTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit kit = new(fixture);

    [Fact]
    public async Task Register_issues_a_ticket_and_duplicates_are_409_until_cancelled()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        var user = await kit.NewUserAsync();

        var first = await kit.RegisterAsync(eventId, ticketTypeId, user.Token);
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        var registration = await EventKit.JsonAsync(first);
        registration["status"]!.GetValue<string>().Should().Be("Registered");
        registration["ticketStatus"]!.GetValue<string>().Should().Be("Valid");
        registration.ToJsonString().Should().NotContain("code");

        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(eventId, ticketTypeId, user.Token),
            HttpStatusCode.Conflict, ProblemTypes.AlreadyRegistered);

        var id = registration["id"]!.GetValue<Guid>();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{id}", null, user.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{id}", null, user.Token),
            HttpStatusCode.Conflict, ProblemTypes.NotCancellable);

        var again = await kit.RegisterAsync(eventId, ticketTypeId, user.Token);
        again.StatusCode.Should().Be(HttpStatusCode.Created);

        await fixture.Database.WithDbAsync(async db =>
        {
            (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(1);
            (await db.Tickets.CountAsync(t => db.EventRegistrations.Any(r => r.Id == t.RegistrationId && r.UserId == user.Id)))
                .Should().Be(2);
            (await db.OutboxMessages.Where(o => o.Type == "registration.cancelled").Select(o => o.Payload).ToListAsync()).Count(p => p.Contains(id.ToString()))
                .Should().Be(1);
        });
    }

    [Fact]
    public async Task Registration_needs_an_idempotency_key_and_replays_or_rejects_reuse()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        var (_, other) = await kit.PublishedEventAsync();
        var user = await kit.NewUserAsync();
        var url = $"/api/v1/events/{eventId}/registrations";

        await EventKit.ShouldBeProblemAsync(await kit.PostIdempotentAsync(url, new { ticketTypeId }, user.Token, key: null),
            HttpStatusCode.BadRequest, ProblemTypes.IdempotencyKeyRequired);

        var key = Guid.NewGuid().ToString();
        var first = await kit.RegisterAsync(eventId, ticketTypeId, user.Token, key);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstBody = await first.Content.ReadAsStringAsync();

        var replay = await kit.RegisterAsync(eventId, ticketTypeId, user.Token, key);
        replay.StatusCode.Should().Be(HttpStatusCode.Created);
        replay.Headers.GetValues("Idempotent-Replayed").Should().Equal("true");
        replay.Headers.Location.Should().Be(first.Headers.Location);
        System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(firstBody), await EventKit.JsonAsync(replay))
            .Should().BeTrue();

        // Same key, different body.
        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(eventId, other, user.Token, key),
            HttpStatusCode.UnprocessableEntity, ProblemTypes.IdempotencyKeyMismatch);

        // Keys are per user: another user may use the same key.
        var second = await kit.NewUserAsync();
        (await kit.RegisterAsync(eventId, ticketTypeId, second.Token, key)).StatusCode.Should().Be(HttpStatusCode.Created);

        await fixture.Database.WithDbAsync(async db =>
            (await db.EventRegistrations.CountAsync(r => r.EventId == eventId)).Should().Be(2));
    }

    [Fact]
    public async Task Domain_errors_are_replayed_too_and_a_running_key_is_409()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 1);
        var buyer = await kit.NewUserAsync();
        (await kit.RegisterAsync(eventId, ticketTypeId, buyer.Token)).EnsureSuccessStatusCode();

        var late = await kit.NewUserAsync();
        var key = Guid.NewGuid().ToString();
        var soldOut = await kit.RegisterAsync(eventId, ticketTypeId, late.Token, key);
        await EventKit.ShouldBeProblemAsync(soldOut, HttpStatusCode.Conflict, ProblemTypes.SoldOut);
        (await EventKit.JsonAsync(soldOut))["waitlistAvailable"]!.GetValue<bool>().Should().BeTrue();
        var replay = await kit.RegisterAsync(eventId, ticketTypeId, late.Token, key);
        await EventKit.ShouldBeProblemAsync(replay, HttpStatusCode.Conflict, ProblemTypes.SoldOut);
        replay.Headers.Contains("Idempotent-Replayed").Should().BeTrue();

        // A key whose first request has not finished yet.
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
        var running = Guid.NewGuid().ToString();
        var url = $"/api/v1/events/{eventId}/registrations";
        var hash = System.Security.Cryptography.SHA256.HashData("x"u8.ToArray());
        (await store.BeginAsync(running, late.Id, $"POST {url}", hash, default)).State.Should().Be(IdempotencyState.Started);
        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(eventId, ticketTypeId, late.Token, running),
            HttpStatusCode.UnprocessableEntity, ProblemTypes.IdempotencyKeyMismatch);
        (await store.BeginAsync(running, late.Id, $"POST {url}", hash, default)).State.Should().Be(IdempotencyState.InFlight);
    }

    [Fact]
    public async Task In_flight_keys_answer_409_through_the_api()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        var user = await kit.NewUserAsync();
        var key = Guid.NewGuid().ToString();

        // Reserve the key exactly as the filter would for this request, without completing it.
        var url = $"/api/v1/events/{eventId}/registrations";
        var json = System.Text.Json.JsonSerializer.Serialize(new EventFlow.Api.Endpoints.Contracts.RegistrationRequest(ticketTypeId),
            ApiJson());
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"POST {url}\n{json}"));
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdempotencyStore>().BeginAsync(key, user.Id, $"POST {url}", hash, default);
        }

        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(eventId, ticketTypeId, user.Token, key),
            HttpStatusCode.Conflict, ProblemTypes.IdempotencyInFlight);
    }

    [Fact]
    public async Task Organizers_cannot_register_for_their_own_event()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(eventId, ticketTypeId, await kit.TokenAsync(EventKit.Organizer)),
            HttpStatusCode.Conflict, ProblemTypes.OwnEvent);
        await EventKit.ShouldBeProblemAsync(await kit.JoinWaitlistAsync(eventId, ticketTypeId, await kit.TokenAsync(EventKit.Organizer)),
            HttpStatusCode.Conflict, ProblemTypes.OwnEvent);
    }

    [Fact]
    public async Task Only_published_events_with_open_sales_take_registrations()
    {
        var user = await kit.NewUserAsync();
        var draft = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        var draftType = (await kit.AddTicketTypeAsync(draft))["id"]!.GetValue<Guid>();
        (await kit.RegisterAsync(draft, draftType, user.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var ev = (await kit.CreateEventAsync(startsIn: TimeSpan.FromDays(20)))["id"]!.GetValue<Guid>();
        var future = (await kit.AddTicketTypeAsync(ev, salesStartsAt: DateTime.UtcNow.AddDays(5)))["id"]!.GetValue<Guid>();
        await kit.MoveInternallyAsync(ev, EventFlow.Domain.Events.EventStatus.Scheduled);
        (await kit.TransitionAsync(ev, "Published", await kit.TokenAsync(EventKit.Organizer))).EnsureSuccessStatusCode();
        await EventKit.ShouldBeProblemAsync(await kit.RegisterAsync(ev, future, user.Token), HttpStatusCode.Conflict, ProblemTypes.SalesClosed);

        var (published, _) = await kit.PublishedEventAsync();
        (await kit.RegisterAsync(published, draftType, user.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound, "the ticket type belongs to another event");
    }

    [Fact]
    public async Task Waitlist_is_only_for_sold_out_types_and_promotion_happens_on_cancel()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 1);
        var holder = await kit.NewUserAsync();
        var waiter1 = await kit.NewUserAsync();
        var waiter2 = await kit.NewUserAsync();

        await EventKit.ShouldBeProblemAsync(await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiter1.Token),
            HttpStatusCode.Conflict, ProblemTypes.WaitlistNotAvailable);

        var held = await EventKit.JsonAsync(await kit.RegisterAsync(eventId, ticketTypeId, holder.Token));
        await EventKit.ShouldBeProblemAsync(await kit.JoinWaitlistAsync(eventId, ticketTypeId, holder.Token),
            HttpStatusCode.Conflict, ProblemTypes.AlreadyRegistered);

        var w1 = await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiter1.Token);
        w1.StatusCode.Should().Be(HttpStatusCode.Created, await w1.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(w1))["position"]!.GetValue<int>().Should().Be(1);
        (await EventKit.JsonAsync(await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiter2.Token)))["position"]!.GetValue<int>().Should().Be(2);
        await EventKit.ShouldBeProblemAsync(await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiter1.Token),
            HttpStatusCode.Conflict, ProblemTypes.AlreadyWaitlisted);

        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{held["id"]}", null, holder.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // waiter1 got the seat in the same transaction; waiter2 is still waiting.
        var mine = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/registrations", waiter1.Token));
        mine["items"]!.AsArray().Should().ContainSingle(r => r!["status"]!.GetValue<string>() == "Registered");
        var waitlist = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/waitlist", waiter1.Token));
        var promotedEntry = waitlist["items"]![0]!;
        promotedEntry["promotedAt"].Should().NotBeNull();
        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/waitlist/{promotedEntry["id"]}", null, waiter1.Token),
            HttpStatusCode.Conflict, ProblemTypes.NotCancellable);

        await fixture.Database.WithDbAsync(async db =>
        {
            (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(1);
            (await db.OutboxMessages.Where(o => o.Type == "registration.promoted").Select(o => o.Payload).ToListAsync()).Count(p => p.Contains(waiter1.Id.ToString()))
                .Should().Be(1);
            (await db.Waitlist.SingleAsync(w => w.UserId == waiter2.Id && w.EventId == eventId)).PromotedAt.Should().BeNull();
        });

        // Leaving the waitlist is a hard delete, audited; it is not visible to anyone else.
        var w2 = (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/waitlist", waiter2.Token)))["items"]![0]!["id"]!.GetValue<Guid>();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/waitlist/{w2}", null, waiter1.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/waitlist/{w2}", null, waiter2.Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await fixture.Database.WithDbAsync(async db =>
        {
            (await db.Waitlist.AnyAsync(w => w.Id == w2)).Should().BeFalse();
            (await db.AuditLogs.AnyAsync(a => a.Action == "waitlist.left" && a.EntityId == w2.ToString())).Should().BeTrue();
        });
    }

    [Fact]
    public async Task Registrations_cannot_be_cancelled_once_the_event_started_or_by_someone_else()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(startsIn: TimeSpan.FromDays(3));
        var user = await kit.NewUserAsync();
        var registration = (await EventKit.JsonAsync(await kit.RegisterAsync(eventId, ticketTypeId, user.Token)))["id"]!.GetValue<Guid>();

        var stranger = await kit.NewUserAsync();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{registration}", null, stranger.Token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        await fixture.Database.ExecuteAsync(
            $"UPDATE events SET starts_at = now() - interval '1 hour', ends_at = now() + interval '2 hours' WHERE id = '{eventId}'");
        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{registration}", null, user.Token),
            HttpStatusCode.Conflict, ProblemTypes.NotCancellable);
    }

    [Fact]
    public async Task Cancelling_an_event_cancels_registrations_and_tickets_and_clears_the_waitlist()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 2);
        var a = await kit.NewUserAsync();
        var b = await kit.NewUserAsync();
        var waiting = await kit.NewUserAsync();
        (await kit.RegisterAsync(eventId, ticketTypeId, a.Token)).EnsureSuccessStatusCode();
        (await kit.RegisterAsync(eventId, ticketTypeId, b.Token)).EnsureSuccessStatusCode();
        (await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiting.Token)).EnsureSuccessStatusCode();

        var cancel = await kit.TransitionAsync(eventId, "Cancelled", token, reason: "Venue flooded");
        cancel.StatusCode.Should().Be(HttpStatusCode.OK, await cancel.Content.ReadAsStringAsync());

        await fixture.Database.WithDbAsync(async db =>
        {
            var ev = await db.Events.FindAsync(eventId);
            ev!.CancellationReason.Should().Be("Venue flooded");
            ev.CancelledAt.Should().NotBeNull();
            (await db.EventRegistrations.Where(r => r.EventId == eventId).Select(r => r.Status).ToListAsync())
                .Should().OnlyContain(s => s == RegistrationStatus.Cancelled).And.HaveCount(2);
            (await db.Tickets.Where(t => db.EventRegistrations.Any(r => r.Id == t.RegistrationId && r.EventId == eventId))
                .Select(t => t.Status).ToListAsync()).Should().OnlyContain(s => s == TicketStatus.Cancelled).And.HaveCount(2);
            (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(0);
            (await db.Waitlist.CountAsync(w => w.EventId == eventId)).Should().Be(0);
            (await db.OutboxMessages.Where(o => o.Type == "event.cancelled").Select(o => o.Payload).ToListAsync()).Count(p => p.Contains(eventId.ToString()))
                .Should().Be(3);
            (await db.AuditLogs.CountAsync(l => l.Action == "event.cancelled" && l.EntityId == eventId.ToString())).Should().Be(1);
        });

        var tickets = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/tickets", a.Token));
        tickets["items"]![0]!["status"]!.GetValue<string>().Should().Be("Cancelled");
    }

    [Fact]
    public async Task Me_lists_are_paged_and_show_only_the_callers_records()
    {
        var (e1, t1) = await kit.PublishedEventAsync();
        var (e2, t2) = await kit.PublishedEventAsync();
        var user = await kit.NewUserAsync();
        var other = await kit.NewUserAsync();
        (await kit.RegisterAsync(e1, t1, user.Token)).EnsureSuccessStatusCode();
        (await kit.RegisterAsync(e2, t2, user.Token)).EnsureSuccessStatusCode();
        (await kit.RegisterAsync(e1, t1, other.Token)).EnsureSuccessStatusCode();

        var page = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/registrations?pageSize=1", user.Token));
        page["totalCount"]!.GetValue<int>().Should().Be(2);
        page["items"]!.AsArray().Should().HaveCount(1);
        var tickets = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/tickets", user.Token));
        tickets["totalCount"]!.GetValue<int>().Should().Be(2);
        tickets.ToJsonString().Should().NotContain("\"code\"");
        (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/me/waitlist", user.Token)))["totalCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task A_single_ticket_is_returned_with_its_event_to_its_owner_only()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        var owner = await kit.NewUserAsync("ticket-owner");
        var other = await kit.NewUserAsync("ticket-other");
        var registration = await EventKit.JsonAsync(await kit.RegisterAsync(eventId, ticketTypeId, owner.Token));
        var ticketId = registration["ticketId"]!.GetValue<Guid>();

        var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/me/tickets/{ticketId}", owner.Token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var ticket = await EventKit.JsonAsync(response);
        ticket["id"]!.GetValue<Guid>().Should().Be(ticketId);
        ticket["registrationId"]!.GetValue<Guid>().Should().Be(registration["id"]!.GetValue<Guid>());
        ticket["event"]!["id"]!.GetValue<Guid>().Should().Be(eventId);
        ticket["event"]!["timeZone"]!.GetValue<string>().Should().NotBeNullOrEmpty();
        ticket["status"]!.GetValue<string>().Should().Be("Valid");
        ticket.ToJsonString().Should().NotContain("\"code\"", "the ticket code never leaves the API");

        // Someone else's ticket and a missing one look the same.
        await EventKit.ShouldBeProblemAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/me/tickets/{ticketId}", other.Token),
            HttpStatusCode.NotFound, "not-found");
        await EventKit.ShouldBeProblemAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/me/tickets/{Guid.NewGuid()}", owner.Token),
            HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Attendee_lists_are_for_the_organizer_and_attendees_read_any_only()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync();
        var user = await kit.NewUserAsync("attendee-list");
        (await kit.RegisterAsync(eventId, ticketTypeId, user.Token)).EnsureSuccessStatusCode();
        var url = $"/api/v1/events/{eventId}/attendees";

        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, url + "?q=attendee-list", await kit.TokenAsync(EventKit.Organizer)));
        list["totalCount"]!.GetValue<int>().Should().Be(1);
        var row = list["items"]![0]!;
        row["email"]!.GetValue<string>().Should().Be(user.Email);
        row["ticketStatus"]!.GetValue<string>().Should().Be("Valid");
        row.AsObject().Select(p => p.Key).Should().NotContain(["code", "passwordHash", "securityStamp", "phoneNumber"]);

        (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, url + "?status=Cancelled", await kit.TokenAsync(EventKit.Organizer))))
            ["totalCount"]!.GetValue<int>().Should().Be(0);
        (await AuthApi.GetAsync(kit.Client, url, await kit.TokenAsync(EventKit.Admin))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.GetAsync(kit.Client, url, user.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, url, await kit.TokenAsync(EventKit.Approver))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, url, (await kit.NewOrganizerAsync()).Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(kit.Client, url + "?status=Nope", await kit.TokenAsync(EventKit.Organizer))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static System.Text.Json.JsonSerializerOptions ApiJson()
    {
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }
}
