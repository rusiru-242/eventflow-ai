using System.Net;
using System.Text.Json.Nodes;
using EventFlow.Domain.Venues;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>§7 tests 2 and 3: free-venue search with price estimates, and availability privacy.</summary>
public class VenueSearchTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly VenueKit kit = new(fixture);

    [Fact]
    public async Task Search_returns_only_active_live_large_enough_free_venues_with_all_features()
    {
        var city = $"Searchville{Guid.NewGuid():N}"[..20];
        var from = VenueKit.Slot(40, 4);
        var to = VenueKit.Slot(40, 10);
        var admin = await kit.AdminAsync();
        async Task<Guid> Venue(int capacity = 100, string[]? features = null, string hourly = "1000.00", string? daily = null) =>
            (await kit.CreateVenueAsync(city: city, capacity: capacity, features: features, hourlyRate: hourly, dailyRate: daily))["id"]!.GetValue<Guid>();

        var full = await Venue(features: ["PROJECTOR", "WIFI"], hourly: "2500.00", daily: "12000.00");
        var wifiOnly = await Venue(capacity: 200, features: ["WIFI"]);
        var small = await Venue(capacity: 30);
        var inactive = await Venue();
        var deleted = await Venue();
        var blocked = await Venue();
        var held = await Venue();
        var confirmed = await Venue();
        var released = await Venue();
        var cancelled = await Venue();
        var backToBack = await Venue();

        var inactiveJson = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/{inactive}", admin));
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{inactive}", VenueKit.VenueBody(city: city, isActive: false),
            admin, $"\"{inactiveJson["version"]!.GetValue<string>()}\"")).EnsureSuccessStatusCode();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{deleted}", null, admin)).EnsureSuccessStatusCode();
        (await kit.BlockAsync(blocked, from.AddHours(5), to.AddHours(5))).EnsureSuccessStatusCode();
        await HoldAsync(held, from.AddHours(-2), from.AddHours(1));
        var toConfirm = await HoldAsync(confirmed, to.AddHours(-1), to.AddHours(3));
        (await kit.ConfirmAsync(toConfirm.ReservationId)).EnsureSuccessStatusCode();
        var toRelease = await HoldAsync(released, from, to);
        (await kit.ReleaseAsync(toRelease.ReservationId, admin)).EnsureSuccessStatusCode();
        var toCancel = await HoldAsync(cancelled, from, to);
        (await kit.Events.TransitionAsync(toCancel.EventId, "Cancelled", await kit.TokenAsync(EventKit.Organizer))).EnsureSuccessStatusCode();
        await HoldAsync(backToBack, from.AddHours(-4), from);   // ends exactly when the window starts
        await HoldAsync(backToBack, to, to.AddHours(2));          // starts exactly when it ends

        var token = await kit.TokenAsync(EventKit.Organizer);
        var result = await SearchAsync(token, from, to, $"&city={city}&minCapacity=50");
        Ids(result).Should().BeEquivalentTo([full, wifiOnly, released, cancelled, backToBack]);
        _ = small;

        var withFeatures = await SearchAsync(token, from, to, $"&city={city}&features=PROJECTOR,WIFI");
        Ids(withFeatures).Should().Equal(full);
        var priced = withFeatures["items"]!.AsArray()[0]!["price"]!;
        var expected = VenuePricing.Estimate(2500m, 12000m, from, to, TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo"));
        priced["amount"]!.GetValue<string>().Should().Be(expected.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        priced["hours"]!.GetValue<int>().Should().Be(6);
        priced["basis"]!.GetValue<string>().Should().Be(expected.Basis.ToString());
        priced["currency"]!.GetValue<string>().Should().Be("LKR");

        // Sorted by capacity by default; paging works.
        var paged = await SearchAsync(token, from, to, $"&city={city}&minCapacity=50&pageSize=2&sort=capacity:desc");
        paged["totalCount"]!.GetValue<int>().Should().Be(5);
        Ids(paged).First().Should().Be(wifiOnly);
    }

    [Fact]
    public async Task Search_validates_its_window()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/venues/search", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var from = VenueKit.Slot(1);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/search?from={EventKit.Iso(from)}&to={EventKit.Iso(from)}", token))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/search?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddDays(40))}", token))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/search?from=2027-01-01T10:00:00%2B05:30&to={EventKit.Iso(from.AddDays(1))}", token))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "times must be UTC");
    }

    [Fact]
    public async Task Availability_shows_details_only_to_callers_who_can_manage_the_venue()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var (otherManager, _) = await kit.NewVenueManagerAsync();
        var venue = (await kit.CreateVenueAsync(managerId: managerId))["id"]!.GetValue<Guid>();
        var (eventId, reservationId, from, to) = await kit.HeldAsync(venue, startsIn: TimeSpan.FromDays(20));
        (await kit.BlockAsync(venue, to.AddDays(1), to.AddDays(1).AddHours(3), manager, reason: "Private maintenance note")).EnsureSuccessStatusCode();
        var url = $"/api/v1/venues/{venue}/availability?from={EventKit.Iso(from.AddDays(-1))}&to={EventKit.Iso(to.AddDays(3))}";

        foreach (var outsider in new[] { await kit.TokenAsync(EventKit.Organizer), otherManager, await kit.TokenAsync(EventKit.Approver) })
        {
            var plain = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, url, outsider));
            plain["detailed"]!.GetValue<bool>().Should().BeFalse();
            var busy = plain["busy"]!.AsArray();
            busy.Select(b => b!["kind"]!.GetValue<string>()).Should().Equal("Reserved", "Blocked");
            foreach (var interval in busy)
            {
                interval!.AsObject().Select(p => p.Key).Should().BeEquivalentTo(["kind", "from", "to"]);
            }

            plain.ToJsonString().Should().NotContain("Private maintenance note").And.NotContain(eventId.ToString());
        }

        foreach (var insider in new[] { manager, await kit.AdminAsync() })
        {
            var detailed = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, url, insider));
            detailed["detailed"]!.GetValue<bool>().Should().BeTrue();
            var reserved = detailed["busy"]!.AsArray()[0]!;
            reserved["reservationId"]!.GetValue<Guid>().Should().Be(reservationId);
            reserved["eventId"]!.GetValue<Guid>().Should().Be(eventId);
            reserved["eventTitle"]!.GetValue<string>().Should().StartWith("Test event");
            reserved["organizerName"]!.GetValue<string>().Should().NotBeNullOrEmpty();
            reserved["reservationStatus"]!.GetValue<string>().Should().Be("Held");
            detailed["busy"]!.AsArray()[1]!["reason"]!.GetValue<string>().Should().Be("Private maintenance note");
        }

        var tooLong = $"/api/v1/venues/{venue}/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddDays(93))}";
        (await AuthApi.GetAsync(kit.Client, tooLong, manager)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/{Guid.NewGuid()}/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}", manager))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_expired_hold_is_not_busy()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, reservationId, from, to) = await kit.HeldAsync(venue, startsIn: TimeSpan.FromDays(25));
        await kit.ExpireHoldAsync(reservationId);
        var availability = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/venues/{venue}/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}", await kit.AdminAsync()));
        availability["busy"]!.AsArray().Should().BeEmpty();
    }

    private async Task<(Guid EventId, Guid ReservationId)> HoldAsync(Guid venueId, DateTime from, DateTime to)
    {
        var ev = await kit.DraftEventAsync(withDates: false);
        var hold = await kit.HoldAsync(ev.Id, venueId, from, to);
        hold.StatusCode.Should().Be(HttpStatusCode.Created, await hold.Content.ReadAsStringAsync());
        return (ev.Id, (await EventKit.JsonAsync(hold))["id"]!.GetValue<Guid>());
    }

    private async Task<JsonNode> SearchAsync(string token, DateTime from, DateTime to, string extra)
    {
        var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/search?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}{extra}", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    private static List<Guid> Ids(JsonNode page) =>
        page["items"]!.AsArray().Select(i => i!["venue"]!["id"]!.GetValue<Guid>()).ToList();
}
