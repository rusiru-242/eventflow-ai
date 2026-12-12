using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Events;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Events;

/// <summary>Helpers for the Phase 05 tests: demo logins, events in any status, ticket types, users and raw HTTP.</summary>
public sealed class EventKit(AuthFixture fixture)
{
    public const string Organizer = "organizer@eventflow.test";
    public const string Attendee = "attendee@eventflow.test";
    public const string Admin = "admin@eventflow.test";
    public const string Approver = "approver@eventflow.test";
    public const string VenueManager = "venues@eventflow.test";
    public const string ResourceManager = "resources@eventflow.test";

    public AuthFixture Fixture => fixture;

    public HttpClient Client { get; } = fixture.Client();

    public async Task<string> TokenAsync(string email) => (await fixture.DemoLoginAsync(email)).AccessToken;

    /// <summary>A new confirmed user (role Attendee) and their token.</summary>
    public async Task<(string Email, string Token, Guid Id)> NewUserAsync(string prefix = "user")
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(Client, prefix);
        var token = (await AuthApi.LoginAsync(Client, email, password)).AccessToken;
        var me = await AuthApi.MeAsync(Client, token);
        return (email, token, me.Id);
    }

    /// <summary>A second organizer, to test that organizers cannot touch each other's events.</summary>
    public async Task<(string Email, string Token, Guid Id)> NewOrganizerAsync()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync(Client, "organizer");
        var me = await AuthApi.MeAsync(Client, (await AuthApi.LoginAsync(Client, email, password)).AccessToken);
        var set = await AuthApi.SendAsync(Client, HttpMethod.Put, $"/api/v1/users/{me.Id}/roles",
            new { roles = new[] { "EventOrganizer" } }, await TokenAsync(Admin));
        set.StatusCode.Should().Be(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync());
        var token = (await AuthApi.LoginAsync(Client, email, password)).AccessToken;
        return (email, token, me.Id);
    }

    public async Task<Guid> CategoryIdAsync()
    {
        var list = await JsonAsync(await AuthApi.GetAsync(Client, "/api/v1/event-categories", null));
        return list.AsArray()[0]!["id"]!.GetValue<Guid>();
    }

    /// <summary>Creates a Draft event through the API. Times default to a 4-hour slot starting in <paramref name="startsIn"/>.</summary>
    public async Task<JsonNode> CreateEventAsync(
        string? token = null, TimeSpan? startsIn = null, TimeSpan? duration = null, string visibility = "Public",
        string? title = null, bool withDates = true, int expectedAttendance = 50)
    {
        var start = DateTime.UtcNow + (startsIn ?? TimeSpan.FromDays(10));
        var body = new
        {
            title = title ?? $"Test event {Guid.NewGuid():N}",
            description = "Integration test event",
            categoryId = await CategoryIdAsync(),
            timeZone = "Asia/Colombo",
            expectedAttendance,
            visibility,
            startsAt = withDates ? Iso(start) : null,
            endsAt = withDates ? Iso(start + (duration ?? TimeSpan.FromHours(4))) : null,
        };
        var response = await AuthApi.PostAsync(Client, "/api/v1/events", body, token ?? await TokenAsync(Organizer));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await JsonAsync(response);
    }

    public async Task<JsonNode> AddTicketTypeAsync(
        Guid eventId, int capacity = 10, string price = "1500.00", string? token = null, string? name = null,
        DateTime? salesStartsAt = null, DateTime? salesEndsAt = null)
    {
        var response = await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/ticket-types",
            new
            {
                name = name ?? $"General {Guid.NewGuid():N}"[..20], price, capacity,
                salesStartsAt = salesStartsAt is { } s ? Iso(s) : null, salesEndsAt = salesEndsAt is { } e ? Iso(e) : null,
            },
            token ?? await TokenAsync(Organizer));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await JsonAsync(response);
    }

    /// <summary>
    /// Walks an event through the internal (planning and approval) transitions with the status changer, as later
    /// phases will, until it reaches <paramref name="target"/>.
    /// </summary>
    public async Task MoveInternallyAsync(Guid eventId, EventStatus target)
    {
        EventStatus[] path =
        [
            EventStatus.Submitted, EventStatus.Planning, EventStatus.ProposalReady, EventStatus.UnderReview,
            EventStatus.Approved, EventStatus.Scheduled,
        ];
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var changer = scope.ServiceProvider.GetRequiredService<EventStatusChanger>();
        foreach (var to in path)
        {
            var current = await fixture.Database.WithDbAsync(async db => (await db.Events.FindAsync(eventId))!.Status);
            if (current == target)
            {
                return;
            }

            var transition = EventStateMachine.Find(current, to)!;
            var actor = transition.Actors.HasFlag(TransitionActor.System) ? TransitionActor.System : TransitionActor.Admin;
            await changer.ChangeAsync(eventId, to, actor, reason: null);
        }
    }

    /// <summary>A Published event with one ticket type of <paramref name="capacity"/> seats. Returns (eventId, ticketTypeId).</summary>
    public async Task<(Guid EventId, Guid TicketTypeId)> PublishedEventAsync(
        int capacity = 10, TimeSpan? startsIn = null, TimeSpan? duration = null, string visibility = "Public", string? token = null)
    {
        var ev = await CreateEventAsync(token, startsIn, duration, visibility);
        var eventId = ev["id"]!.GetValue<Guid>();
        var ticketType = await AddTicketTypeAsync(eventId, capacity, token: token);
        await MoveInternallyAsync(eventId, EventStatus.Scheduled);
        var published = await TransitionAsync(eventId, "Published", token ?? await TokenAsync(Organizer));
        published.StatusCode.Should().Be(HttpStatusCode.OK, await published.Content.ReadAsStringAsync());
        return (eventId, ticketType["id"]!.GetValue<Guid>());
    }

    public Task<HttpResponseMessage> TransitionAsync(Guid eventId, string to, string token, string? reason = null) =>
        AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/transitions", new { to, reason }, token);

    public Task<HttpResponseMessage> RegisterAsync(Guid eventId, Guid ticketTypeId, string token, string? key = null) =>
        PostIdempotentAsync($"/api/v1/events/{eventId}/registrations", new { ticketTypeId }, token, key ?? Guid.NewGuid().ToString());

    public Task<HttpResponseMessage> JoinWaitlistAsync(Guid eventId, Guid ticketTypeId, string token, string? key = null) =>
        PostIdempotentAsync($"/api/v1/events/{eventId}/waitlist", new { ticketTypeId }, token, key ?? Guid.NewGuid().ToString());

    public async Task<HttpResponseMessage> PostIdempotentAsync(string url, object body, string token, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url, UriKind.Relative))
        {
            Content = JsonContent.Create(body, options: AuthApi.Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await Client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> SendWithIfMatchAsync(HttpMethod method, string url, object? body, string token, string? etag)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative))
        {
            Content = body is null ? null : JsonContent.Create(body, options: AuthApi.Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        return await Client.SendAsync(request);
    }

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(text) ?? throw new InvalidOperationException("Empty body.");
    }

    /// <summary>The ProblemDetails type slug (after the urn prefix).</summary>
    public static async Task<string?> ProblemTypeAsync(HttpResponseMessage response)
    {
        var json = await JsonAsync(response);
        return json["type"]?.GetValue<string>()?.Replace("urn:eventflow:problems:", "", StringComparison.Ordinal);
    }

    public static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        (await ProblemTypeAsync(response)).Should().Be(type, body);
    }

    public static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
}
