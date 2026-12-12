using System.Net;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Events;

/// <summary>§7 test 5: ticket type rules per event status, capacity vs sold, delete rules and the platform currency.</summary>
public class TicketTypeTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit kit = new(fixture);

    [Fact]
    public async Task Ticket_types_use_the_platform_currency_and_string_money()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var id = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();

        var created = await kit.AddTicketTypeAsync(id, price: "2500.5");
        created["price"]!.GetValue<string>().Should().Be("2500.50");
        created["currency"]!.GetValue<string>().Should().Be("LKR");

        var usd = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{id}/ticket-types",
            new { name = "VIP", price = "10.00", currency = "USD", capacity = 5 }, token);
        await EventKit.ShouldBeProblemAsync(usd, HttpStatusCode.UnprocessableEntity, ProblemTypes.CurrencyNotAllowed);

        foreach (var price in new[] { "-1.00", "1.234", "abc", "" })
        {
            var bad = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{id}/ticket-types",
                new { name = "Bad", price, capacity = 5 }, token);
            bad.StatusCode.Should().Be(HttpStatusCode.BadRequest, price);
        }

        // A number instead of a string is not accepted either: money is never a float.
        var number = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{id}/ticket-types",
            new { name = "Num", price = 10.5, capacity = 5 }, token);
        number.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var duplicate = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{id}/ticket-types",
            new { name = created["name"]!.GetValue<string>(), price = "1.00", capacity = 5 }, token);
        await EventKit.ShouldBeProblemAsync(duplicate, HttpStatusCode.Conflict, ProblemTypes.DuplicateName);
    }

    [Fact]
    public async Task Sales_must_end_by_the_end_of_the_event()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var ev = await kit.CreateEventAsync(startsIn: TimeSpan.FromDays(5));
        var endsAt = DateTime.Parse(ev["endsAt"]!.GetValue<string>(), null, System.Globalization.DateTimeStyles.RoundtripKind);
        var response = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{ev["id"]}/ticket-types",
            new { name = "Late", price = "1.00", capacity = 5, salesEndsAt = EventKit.Iso(endsAt.AddHours(1)) }, token);
        await EventKit.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Validation);
    }

    [Fact]
    public async Task Published_events_only_accept_capacity_increases_and_later_sales_end()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 10);
        var url = $"/api/v1/events/{eventId}/ticket-types/{ticketTypeId}";

        async Task<(System.Text.Json.Nodes.JsonNode Body, string ETag)> ReadAsync()
        {
            var r = await AuthApi.GetAsync(kit.Client, url, token);
            return (await EventKit.JsonAsync(r), r.Headers.ETag!.Tag);
        }

        object Body(System.Text.Json.Nodes.JsonNode tt, int? capacity = null, string? price = null, string? name = null) => new
        {
            name = name ?? tt["name"]!.GetValue<string>(),
            price = price ?? tt["price"]!.GetValue<string>(),
            capacity = capacity ?? tt["capacity"]!.GetValue<int>(),
            salesStartsAt = tt["salesStartsAt"]?.GetValue<string>(),
            salesEndsAt = tt["salesEndsAt"]?.GetValue<string>(),
        };

        var (tt, etag) = await ReadAsync();
        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Put, url, Body(tt, capacity: 5), token, etag),
            HttpStatusCode.Conflict, ProblemTypes.NotEditable);
        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Put, url, Body(tt, price: "1.00"), token, etag),
            HttpStatusCode.Conflict, ProblemTypes.NotEditable);

        var bigger = await kit.SendWithIfMatchAsync(HttpMethod.Put, url, Body(tt, capacity: 20), token, etag);
        bigger.StatusCode.Should().Be(HttpStatusCode.OK, await bigger.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(bigger))["capacity"]!.GetValue<int>().Should().Be(20);

        // No deleting once published, and no new ticket types either.
        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, url, null, token),
            HttpStatusCode.Conflict, ProblemTypes.NotEditable);
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{eventId}/ticket-types",
            new { name = "Extra", price = "1.00", capacity = 5 }, token), HttpStatusCode.Conflict, ProblemTypes.NotEditable);
    }

    [Fact]
    public async Task Capacity_never_drops_below_sold_and_sold_types_cannot_be_deleted()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 3);
        var buyers = new[] { await kit.NewUserAsync(), await kit.NewUserAsync() };
        foreach (var buyer in buyers)
        {
            (await kit.RegisterAsync(eventId, ticketTypeId, buyer.Token)).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Move the event back to an editable status directly (only to test the ticket-type rules there).
        await fixture.Database.ExecuteAsync($"UPDATE events SET status = 'Scheduled', published_at = NULL WHERE id = '{eventId}'");
        var url = $"/api/v1/events/{eventId}/ticket-types/{ticketTypeId}";
        var read = await AuthApi.GetAsync(kit.Client, url, token);
        var tt = await EventKit.JsonAsync(read);
        tt["sold"]!.GetValue<int>().Should().Be(2);

        var lower = await kit.SendWithIfMatchAsync(HttpMethod.Put, url,
            new { name = tt["name"]!.GetValue<string>(), price = "1.00", capacity = 1 }, token, read.Headers.ETag!.Tag);
        await EventKit.ShouldBeProblemAsync(lower, HttpStatusCode.Conflict, ProblemTypes.CapacityBelowSold);

        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, url, null, token),
            HttpStatusCode.Conflict, ProblemTypes.TicketTypeInUse);
    }

    [Fact]
    public async Task Draft_ticket_types_can_be_edited_and_deleted_and_others_cannot_touch_them()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var eventId = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        var tt = await kit.AddTicketTypeAsync(eventId);
        var url = $"/api/v1/events/{eventId}/ticket-types/{tt["id"]}";
        var other = await kit.NewOrganizerAsync();

        (await AuthApi.GetAsync(kit.Client, url, other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, url, null, other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{eventId}/ticket-types", new { name = "X", price = "1.00", capacity = 1 },
            await kit.TokenAsync(EventKit.Attendee))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var read = await AuthApi.GetAsync(kit.Client, url, token);
        await EventKit.ShouldBeProblemAsync(await AuthApi.SendAsync(kit.Client, HttpMethod.Put, url,
            new { name = "Early bird", price = "999.99", capacity = 3 }, token), HttpStatusCode.PreconditionRequired, ProblemTypes.PreconditionRequired);
        var put = await kit.SendWithIfMatchAsync(HttpMethod.Put, url, new { name = "Early bird", price = "999.99", capacity = 3 }, token,
            read.Headers.ETag!.Tag);
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());

        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, url, null, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AuthApi.GetAsync(kit.Client, url, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Terminal_events_reject_ticket_type_changes()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var eventId = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        await kit.AddTicketTypeAsync(eventId);
        (await kit.TransitionAsync(eventId, nameof(EventStatus.Cancelled), token)).EnsureSuccessStatusCode();

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{eventId}/ticket-types",
            new { name = "Late", price = "1.00", capacity = 1 }, token), HttpStatusCode.Conflict, ProblemTypes.NotEditable);
    }
}
