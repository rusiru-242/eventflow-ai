using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Venues;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>Helpers for the Phase 07 tests: categories, equipment, units, allocations, movements and raw time travel.</summary>
public sealed class ResourceKit(AuthFixture fixture)
{
    public VenueKit Venues { get; } = new(fixture);

    public EventKit Events => Venues.Events;

    public HttpClient Client => Events.Client;

    public Task<string> AdminAsync() => Venues.AdminAsync();

    public Task<string> ManagerAsync() => Events.TokenAsync(EventKit.ResourceManager);

    public Task<string> OrganizerAsync() => Events.TokenAsync(EventKit.Organizer);

    public async Task<Guid> CategoryAsync(string? name = null)
    {
        var response = await AuthApi.PostAsync(Client, "/api/v1/equipment-categories",
            new { name = name ?? $"Category {Guid.NewGuid():N}"[..30] }, await ManagerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["id"]!.GetValue<Guid>();
    }

    public static object EquipmentBody(
        Guid categoryId, string? name = null, string? sku = null, string dailyRate = "1000.00", bool serialized = false,
        int? initialQuantity = null, bool isActive = true, string? currency = null) => new
    {
        categoryId,
        name = name ?? $"Item {Guid.NewGuid():N}"[..20],
        sku,
        description = "Integration test equipment",
        unitOfMeasure = "unit",
        dailyRate,
        currency,
        isSerialized = serialized,
        isActive,
        initialQuantity,
    };

    /// <summary>A non-serialized item with <paramref name="stock"/> units (or a serialized one with that many units).</summary>
    public async Task<Guid> EquipmentAsync(int stock = 10, bool serialized = false, string dailyRate = "1000.00", Guid? categoryId = null)
    {
        var response = await AuthApi.PostAsync(Client, "/api/v1/equipment",
            EquipmentBody(categoryId ?? await CategoryAsync(), dailyRate: dailyRate, serialized: serialized,
                initialQuantity: serialized ? null : stock), await ManagerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var id = (await EventKit.JsonAsync(response))["id"]!.GetValue<Guid>();
        if (serialized)
        {
            for (var i = 0; i < stock; i++)
            {
                await UnitAsync(id, $"SN-{i:000}");
            }
        }

        return id;
    }

    public async Task<Guid> UnitAsync(Guid equipmentId, string serial)
    {
        var response = await AuthApi.PostAsync(Client, $"/api/v1/equipment/{equipmentId}/units", new { serialNumber = serial }, await ManagerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["id"]!.GetValue<Guid>();
    }

    public async Task<JsonNode> GetEquipmentAsync(Guid id) =>
        await EventKit.JsonAsync(await AuthApi.GetAsync(Client, $"/api/v1/equipment/{id}", await ManagerAsync()));

    public async Task<HttpResponseMessage> AllocateAsync(
        Guid eventId, DateTime from, DateTime to, IEnumerable<(Guid Id, int Quantity)> items, string? token = null, string? key = null) =>
        await Events.PostIdempotentAsync($"/api/v1/events/{eventId}/allocations",
            new { items = items.Select(i => new { equipmentId = i.Id, quantity = i.Quantity }).ToArray(), from = EventKit.Iso(from), to = EventKit.Iso(to) },
            token ?? await OrganizerAsync(), key ?? Guid.NewGuid().ToString());

    /// <summary>Allocates and expects 201; returns the allocation ids in request order.</summary>
    public async Task<List<Guid>> AllocatedAsync(Guid eventId, DateTime from, DateTime to, params (Guid Id, int Quantity)[] items)
    {
        var response = await AllocateAsync(eventId, from, to, items);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["allocations"]!.AsArray().Select(a => a!["id"]!.GetValue<Guid>()).ToList();
    }

    /// <summary>A Draft event without dates (no cover rule) owned by the demo organizer.</summary>
    public async Task<Guid> UndatedEventAsync() => (await Venues.DraftEventAsync(withDates: false)).Id;

    public async Task<HttpResponseMessage> ConfirmAsync(Guid allocationId, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/allocations/{allocationId}/confirm", new { }, token ?? await ManagerAsync());

    public async Task<HttpResponseMessage> ReleaseAsync(Guid allocationId, string? token = null, string? reason = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/allocations/{allocationId}/release", new { reason }, token ?? await ManagerAsync());

    public async Task<HttpResponseMessage> MoveAsync(Guid allocationId, string type, int quantity = 1, Guid? unitId = null, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/allocations/{allocationId}/movements",
            new { type, quantity, equipmentUnitId = unitId, notes = "test" }, token ?? await ManagerAsync());

    public async Task<JsonNode> AvailabilityAsync(Guid equipmentId, DateTime from, DateTime to, int qty = 1, string? token = null)
    {
        var response = await AuthApi.GetAsync(Client,
            $"/api/v1/equipment/{equipmentId}/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}&qty={qty}", token ?? await ManagerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    public Task ExpireAsync(Guid allocationId) =>
        fixture.Database.ExecuteAsync($"UPDATE resource_allocations SET hold_expires_at = now() - interval '1 minute' WHERE id = '{allocationId}'");

    /// <summary>Inserts an allocation row directly (for the SQL peak cases): Held (live or <paramref name="expired"/>) or Released.</summary>
    public Task InsertAllocationAsync(Guid equipmentId, Guid eventId, DateTime from, DateTime to, int quantity, string status = "Held", bool expired = false) =>
        fixture.Database.ExecuteAsync(string.Create(CultureInfo.InvariantCulture,
            $"""
             INSERT INTO resource_allocations (id, equipment_id, event_id, quantity, during, status, hold_expires_at)
             VALUES (gen_random_uuid(), '{equipmentId}', '{eventId}', {quantity},
                     tstzrange('{from:O}', '{to:O}', '[)'), '{status}',
                     {(status == "Held" ? (expired ? "now() - interval '1 minute'" : "now() + interval '1 day'") : "NULL")})
             """));

    public Task<string?> StatusAsync(Guid allocationId) =>
        fixture.Database.ScalarAsync<string>($"SELECT status FROM resource_allocations WHERE id = '{allocationId}'");

    /// <summary>
    /// Deadlocks PostgreSQL has counted in this test class's database. A backend flushes its statistics when it goes
    /// idle, but at most once a second, and otherwise up to ten seconds later; so this waits <see cref="StatsFlush"/> first.
    /// </summary>
    public async Task<long> SettledDeadlocksAsync()
    {
        await Task.Delay(StatsFlush);
        await fixture.Database.ExecuteAsync("SELECT pg_stat_clear_snapshot()");
        return await fixture.Database.ScalarAsync<long>("SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()");
    }

    public static readonly TimeSpan StatsFlush = TimeSpan.FromSeconds(11);

    /// <summary>
    /// Commands of the API (every instance of this fixture) that failed with a deadlock, seen at once by a command
    /// interceptor, unlike the statistics; the retrying execution strategy would otherwise hide them.
    /// </summary>
    public int DeadlockedCommands() => fixture.Deadlocks.Count;

    /// <summary>Tomorrow at 00:00 UTC plus <paramref name="days"/> days and <paramref name="hours"/> hours.</summary>
    public static DateTime Slot(int days, double hours = 0) => VenueKit.Slot(days, hours);
}
