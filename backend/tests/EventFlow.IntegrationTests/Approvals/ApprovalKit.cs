using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Resources;
using EventFlow.IntegrationTests.Venues;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>An event ready for submission: a venue hold covering it, optional equipment holds and a budget.</summary>
public sealed record PreparedEvent(Guid EventId, Guid VenueId, Guid ReservationId, IReadOnlyList<Guid> AllocationIds, Guid? EquipmentId, DateTime From, DateTime To);

/// <summary>Helpers for the Phase 08 tests: budgets, items, suggestions, submission, decisions and scheduling.</summary>
public sealed class ApprovalKit(AuthFixture fixture)
{
    public const string Approver2 = "approver2@eventflow.test";

    public ResourceKit Resources { get; } = new(fixture);

    public VenueKit Venues => Resources.Venues;

    public EventKit Events => Resources.Events;

    public HttpClient Client => Events.Client;

    public AuthFixture Fixture => fixture;

    public Task<string> OrganizerAsync() => Events.TokenAsync(EventKit.Organizer);

    public Task<string> AdminAsync() => Events.TokenAsync(EventKit.Admin);

    public Task<string> ApproverAsync() => Events.TokenAsync(EventKit.Approver);

    public Task<string> Approver2Async() => Events.TokenAsync(Approver2);

    public Task<string> VenueManagerAsync() => Events.TokenAsync(EventKit.VenueManager);

    public Task<string> ResourceManagerAsync() => Events.TokenAsync(EventKit.ResourceManager);

    public async Task<Guid> UserIdAsync(string email) => (await AuthApi.MeAsync(Client, await Events.TokenAsync(email))).Id;

    /// <summary>A new venue managed by the demo venue manager (1000.00 an hour).</summary>
    public async Task<Guid> ManagedVenueAsync(string hourlyRate = "1000.00") =>
        (await Venues.CreateVenueAsync(managerId: await UserIdAsync(EventKit.VenueManager), capacity: 500, hourlyRate: hourlyRate))["id"]!
        .GetValue<Guid>();

    /// <summary>
    /// A Draft event of <paramref name="token"/> (default organizer) with a venue hold, optionally one equipment hold
    /// (2 units at 2000.00 a day) and a budget with <paramref name="totalLimit"/> and the suggestions accepted.
    /// </summary>
    public async Task<PreparedEvent> PreparedEventAsync(
        string totalLimit = "1000000.00", bool withEquipment = true, string? token = null, bool withBudget = true, int startsInDays = 30)
    {
        token ??= await OrganizerAsync();
        var venueId = await ManagedVenueAsync();
        var held = await Venues.HeldAsync(venueId, TimeSpan.FromDays(startsInDays), token);
        var allocations = new List<Guid>();
        Guid? equipmentId = null;
        if (withEquipment)
        {
            equipmentId = await Resources.EquipmentAsync(10, dailyRate: "2000.00");
            var response = await Resources.AllocateAsync(held.EventId, held.From, held.To, [(equipmentId.Value, 2)], token);
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            allocations.AddRange((await EventKit.JsonAsync(response))["allocations"]!.AsArray().Select(a => a!["id"]!.GetValue<Guid>()));
        }

        if (withBudget)
        {
            (await CreateBudgetAsync(held.EventId, totalLimit, token)).StatusCode.Should().Be(HttpStatusCode.Created);
            var keys = (await SuggestionsAsync(held.EventId, token))["items"]!.AsArray().Select(s => s!["key"]!.GetValue<string>()).ToArray();
            var accepted = await AcceptAsync(held.EventId, keys, token);
            accepted.StatusCode.Should().Be(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
        }

        return new PreparedEvent(held.EventId, venueId, held.ReservationId, allocations, equipmentId, held.From, held.To);
    }

    // ---- Budgets ----

    public async Task<HttpResponseMessage> CreateBudgetAsync(Guid eventId, string totalLimit, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/budget", new { totalLimit }, token ?? await OrganizerAsync());

    public async Task<HttpResponseMessage> GetBudgetAsync(Guid eventId, string? token = null) =>
        await AuthApi.GetAsync(Client, $"/api/v1/events/{eventId}/budget", token ?? await OrganizerAsync());

    public async Task<JsonNode> BudgetAsync(Guid eventId, string? token = null)
    {
        var response = await GetBudgetAsync(eventId, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    public async Task<HttpResponseMessage> AddItemAsync(
        Guid eventId, string category, decimal quantity, string unitCost, string? token = null, string description = "Test line") =>
        await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/budget/items",
            new { category, description, quantity, unitCost }, token ?? await OrganizerAsync());

    public async Task<JsonNode> ItemAsync(Guid eventId, string category, decimal quantity, string unitCost, string? token = null)
    {
        var response = await AddItemAsync(eventId, category, quantity, unitCost, token);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    public async Task<JsonNode> SuggestionsAsync(Guid eventId, string? token = null)
    {
        var response = await AuthApi.GetAsync(Client, $"/api/v1/events/{eventId}/budget/suggestions", token ?? await OrganizerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    public async Task<HttpResponseMessage> AcceptAsync(Guid eventId, IEnumerable<string> keys, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/budget/suggestions/accept", new { keys = keys.ToArray() },
            token ?? await OrganizerAsync());

    public async Task<HttpResponseMessage> ExpenseAsync(Guid eventId, string amount, Guid? budgetItemId = null, string? token = null) =>
        await Events.PostIdempotentAsync($"/api/v1/events/{eventId}/expenses",
            new { amount, incurredAt = EventKit.Iso(DateTime.UtcNow.AddMinutes(-5)), description = "Deposit", budgetItemId },
            token ?? await OrganizerAsync(), Guid.NewGuid().ToString());

    // ---- Approvals ----

    public async Task<HttpResponseMessage> SubmitAsync(Guid eventId, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/submit-for-approval", new { }, token ?? await OrganizerAsync());

    /// <summary>Submits and expects 200; returns the new request's id.</summary>
    public async Task<Guid> SubmittedAsync(Guid eventId, string? token = null)
    {
        var response = await SubmitAsync(eventId, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["request"]!["id"]!.GetValue<Guid>();
    }

    public async Task<HttpResponseMessage> DecideAsync(Guid requestId, string decision, string token, string? comment = null, bool? @override = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/approvals/{requestId}/decisions", new { decision, comment, @override }, token);

    public async Task<HttpResponseMessage> ScheduleAsync(Guid eventId, string? token = null) =>
        await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/schedule", new { }, token ?? await OrganizerAsync());

    /// <summary>Approved event: submit, approve as the demo approver, then confirm the reservation and allocations.</summary>
    public async Task<Guid> ApprovedAndConfirmedAsync(PreparedEvent prepared)
    {
        var request = await SubmittedAsync(prepared.EventId);
        (await DecideAsync(request, "Approve", await ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Venues.ConfirmAsync(prepared.ReservationId, await VenueManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var allocation in prepared.AllocationIds)
        {
            (await Resources.ConfirmAsync(allocation, await ResourceManagerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        return request;
    }

    /// <summary>Creates a ManualEvent policy as the admin (e.g. high value with a quorum of 2).</summary>
    public async Task<Guid> PolicyAsync(object condition, int minApprovals, int sortOrder, string name = "Test policy", string appliesTo = "ManualEvent")
    {
        var response = await AuthApi.PostAsync(Client, "/api/v1/approval-policies",
            new { name, appliesTo, condition, requiredRole = "EventApprover", minApprovals, sortOrder, isActive = true }, await AdminAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await EventKit.JsonAsync(response))["id"]!.GetValue<Guid>();
    }

    /// <summary>The condition "budget.total &gt; 1,000,000".</summary>
    public static object HighValue => new { all = new[] { new { field = "budget.total", op = "gt", value = 1_000_000 } } };

    // ---- Database ----

    public Task<string?> EventStatusAsync(Guid eventId) => fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{eventId}'");

    public Task<string?> ReservationStatusAsync(Guid id) => fixture.Database.ScalarAsync<string>($"SELECT status FROM venue_reservations WHERE id = '{id}'");

    public Task<long> CountAsync(string sql) => fixture.Database.ScalarAsync<long>(sql);

    public Task<long> OutboxAsync(string type, Guid id) =>
        CountAsync($"SELECT count(*) FROM outbox_messages WHERE type = '{type}' AND payload::text LIKE '%{id}%'");

    public Task<long> AuditAsync(string action, Guid entityId) =>
        CountAsync($"SELECT count(*) FROM audit_logs WHERE action = '{action}' AND entity_id = '{entityId}'");
}
