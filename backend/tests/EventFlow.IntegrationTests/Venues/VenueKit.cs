using System.Net;
using System.Text.Json.Nodes;
using EventFlow.Domain.Events;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>Helpers for the Phase 06 tests: venue managers, venues, holds, blocks and raw database time travel.</summary>
public sealed class VenueKit(AuthFixture fixture)
{
    public EventKit Events { get; } = new(fixture);

    public HttpClient Client => Events.Client;

    public Task<string> TokenAsync(string email) => Events.TokenAsync(email);

    public Task<string> AdminAsync() => Events.TokenAsync(EventKit.Admin);

    /// <summary>A new user with only the VenueManager role.</summary>
    public async Task<(string Token, Guid Id)> NewVenueManagerAsync() => await NewUserWithRoleAsync("VenueManager");

    public async Task<(string Token, Guid Id)> NewUserWithRoleAsync(string role)
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(Client, role.ToLowerInvariant());
        var me = await AuthApi.MeAsync(Client, (await AuthApi.LoginAsync(Client, email, password)).AccessToken);
        var set = await AuthApi.SendAsync(Client, HttpMethod.Put, $"/api/v1/users/{me.Id}/roles", new { roles = new[] { role } }, await AdminAsync());
        set.StatusCode.Should().Be(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync());
        return ((await AuthApi.LoginAsync(Client, email, password)).AccessToken, me.Id);
    }

    public async Task<Dictionary<string, Guid>> FeatureIdsAsync()
    {
        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(Client, "/api/v1/venue-features", await AdminAsync()));
        return list.AsArray().ToDictionary(f => f!["code"]!.GetValue<string>(), f => f!["id"]!.GetValue<Guid>());
    }

    public static object VenueBody(
        string? name = null, int capacity = 100, string city = "Colombo", string hourlyRate = "1000.00", string? dailyRate = null,
        string timeZone = "Asia/Colombo", bool isActive = true, IEnumerable<Guid>? features = null, string? currency = null) => new
    {
        name = name ?? $"Test venue {Guid.NewGuid():N}"[..24],
        description = "Integration test venue",
        addressLine1 = "1 Test Road",
        city,
        country = "LK",
        capacity,
        hourlyRate,
        dailyRate,
        currency,
        timeZone,
        isActive,
        features = (features ?? []).Select(id => new { featureId = id, notes = "test" }).ToArray(),
    };

    /// <summary>Creates a venue as <paramref name="token"/> (default: admin) and optionally assigns its manager.</summary>
    public async Task<JsonNode> CreateVenueAsync(
        string? token = null, Guid? managerId = null, int capacity = 100, string city = "Colombo", string hourlyRate = "1000.00",
        string? dailyRate = null, string timeZone = "Asia/Colombo", IEnumerable<string>? features = null, string? name = null)
    {
        var ids = new List<Guid>();
        if (features is not null)
        {
            var all = await FeatureIdsAsync();
            ids.AddRange(features.Select(c => all[c]));
        }

        var response = await AuthApi.PostAsync(Client, "/api/v1/venues",
            VenueBody(name, capacity, city, hourlyRate, dailyRate, timeZone, features: ids), token ?? await AdminAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var venue = await EventKit.JsonAsync(response);
        if (managerId is { } manager)
        {
            var assigned = await AssignManagerAsync(venue["id"]!.GetValue<Guid>(), manager);
            assigned.StatusCode.Should().Be(HttpStatusCode.OK, await assigned.Content.ReadAsStringAsync());
            venue = await EventKit.JsonAsync(assigned);
        }

        return venue;
    }

    public async Task<HttpResponseMessage> AssignManagerAsync(Guid venueId, Guid? managerId, string? token = null) =>
        await AuthApi.SendAsync(Client, HttpMethod.Put, $"/api/v1/venues/{venueId}/manager", new { managerId }, token ?? await AdminAsync());

    /// <summary>A Draft event (organizer by default) with [start, start + duration) in <paramref name="startsIn"/>.</summary>
    public async Task<(Guid Id, DateTime StartsAt, DateTime EndsAt)> DraftEventAsync(
        string? token = null, TimeSpan? startsIn = null, TimeSpan? duration = null, int expectedAttendance = 50, bool withDates = true)
    {
        var ev = await Events.CreateEventAsync(token, startsIn ?? TimeSpan.FromDays(30), duration ?? TimeSpan.FromHours(4),
            withDates: withDates, expectedAttendance: expectedAttendance);
        return (ev["id"]!.GetValue<Guid>(),
            withDates ? ev["startsAt"]!.GetValue<DateTime>().ToUniversalTime() : default,
            withDates ? ev["endsAt"]!.GetValue<DateTime>().ToUniversalTime() : default);
    }

    public async Task<HttpResponseMessage> HoldAsync(Guid eventId, Guid venueId, DateTime from, DateTime to, string? token = null, string? key = null) =>
        await Events.PostIdempotentAsync($"/api/v1/events/{eventId}/reservations",
            new { venueId, from = EventKit.Iso(from), to = EventKit.Iso(to) }, token ?? await TokenAsync(EventKit.Organizer),
            key ?? Guid.NewGuid().ToString());

    /// <summary>A Draft event and a hold on <paramref name="venueId"/> covering it. Returns (eventId, reservationId).</summary>
    public async Task<(Guid EventId, Guid ReservationId, DateTime From, DateTime To)> HeldAsync(
        Guid venueId, TimeSpan? startsIn = null, string? token = null)
    {
        var ev = await DraftEventAsync(token, startsIn);
        var from = ev.StartsAt.AddHours(-1);
        var to = ev.EndsAt.AddHours(1);
        var hold = await HoldAsync(ev.Id, venueId, from, to, token);
        hold.StatusCode.Should().Be(HttpStatusCode.Created, await hold.Content.ReadAsStringAsync());
        return (ev.Id, (await EventKit.JsonAsync(hold))["id"]!.GetValue<Guid>(), from, to);
    }

    public async Task<HttpResponseMessage> BlockAsync(Guid venueId, DateTime from, DateTime to, string? token = null, string reason = "Maintenance") =>
        await AuthApi.PostAsync(Client, $"/api/v1/venues/{venueId}/blocks",
            new { from = EventKit.Iso(from), to = EventKit.Iso(to), reason }, token ?? await AdminAsync());

    public async Task<HttpResponseMessage> ConfirmAsync(Guid reservationId, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/reservations/{reservationId}/confirm", new { }, token ?? await AdminAsync());

    public async Task<HttpResponseMessage> ReleaseAsync(Guid reservationId, string token, string? reason = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/reservations/{reservationId}/release", new { reason }, token);

    /// <summary>Moves a hold's expiry into the past (the database owner bypasses no trigger: this only changes the expiry).</summary>
    public Task ExpireHoldAsync(Guid reservationId) =>
        fixture.Database.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE venue_reservations SET hold_expires_at = now() - interval '1 minute' WHERE id = {reservationId}"));

    public Task MoveEventAsync(Guid eventId, EventStatus status) => Events.MoveInternallyAsync(eventId, status);

    /// <summary>Tomorrow at 00:00 UTC plus <paramref name="days"/> days and <paramref name="hours"/> hours: a clean slot base.</summary>
    public static DateTime Slot(int days, double hours = 0) => DateTime.UtcNow.Date.AddDays(1 + days).AddHours(hours);
}
