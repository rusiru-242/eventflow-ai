using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Jobs;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Infrastructure;
using EventFlow.IntegrationTests.Notifications;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>What the API sent to the AI service; answers with <see cref="Status"/>.</summary>
public sealed class FakeAiService : HttpMessageHandler
{
    public sealed record Call(string Path, string Token, string IdempotencyKey, string RequestId, JsonNode Body);

    private readonly List<Call> _calls = [];

    public HttpStatusCode Status { get; set; } = HttpStatusCode.Accepted;

    public IReadOnlyList<Call> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        lock (_calls)
        {
            _calls.Add(new Call(request.RequestUri!.AbsolutePath, request.Headers.Authorization!.Parameter!,
                request.Headers.GetValues("Idempotency-Key").Single(), request.Headers.GetValues("X-Request-ID").Single(), body));
        }

        return new HttpResponseMessage(Status);
    }
}

/// <summary>An API instance with the AI service configured (a fake one), on the fixture's database and a test clock.</summary>
public sealed class AiKit : IAsyncDisposable
{
    public string Secret { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public string PreviousSecret { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public AiKit(AuthFixture fixture, Action<Dictionary<string, string?>>? settings = null)
    {
        Fixture = fixture;
        Kit = new EventKit(fixture);
        Factory = fixture.CreateFactory(s =>
        {
            s["Jwt:SigningKey"] = fixture.Factory.SigningKey; // the fixture's cached logins work here too
            s["AiService:BaseUrl"] = "http://ai-service.test";
            s["AiService:SharedSecret"] = Secret;
            s["AiService:PreviousSharedSecret"] = PreviousSecret;
            settings?.Invoke(s);
        });
        var configure = Factory.ConfigureServices!;
        Factory.ConfigureServices = services =>
        {
            configure(services);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddHttpClient<AiServiceClient>().ConfigurePrimaryHttpMessageHandler(() => Service);
        };
        Client = fixture.Client(Factory);
    }

    public AuthFixture Fixture { get; }

    public EventKit Kit { get; }

    public DatabaseApiFactory Factory { get; }

    public HttpClient Client { get; }

    public FakeAiService Service { get; } = new();

    public ManualTimeProvider Clock { get; } = new();

    public async ValueTask DisposeAsync() => await Factory.DisposeAsync();

    public async Task DispatchAsync() => await NotificationKit.RunAsync<AiRunDispatcherJob>(Factory);

    /// <summary>A new draft event with a saved planning request: its queued run.</summary>
    public async Task<(Guid EventId, Guid RunId, string Organizer)> QueueRunAsync(string? token = null, string? notes = null)
    {
        var organizer = token ?? await Kit.TokenAsync(EventKit.Organizer);
        var eventId = (await Kit.CreateEventAsync(organizer))["id"]!.GetValue<Guid>();
        var runId = await RequestPlanningAsync(eventId, organizer, notes);
        return (eventId, runId, organizer);
    }

    public async Task<Guid> RequestPlanningAsync(Guid eventId, string token, string? notes = null)
    {
        var response = await AuthApi.PostAsync(Client, $"/api/v1/events/{eventId}/planning-requests", new
        {
            objectives = "A jazz evening",
            requirements = new
            {
                expectedAttendance = 80,
                preferredWindow = new { from = "2027-06-01T12:00:00Z", to = "2027-06-01T18:00:00Z" },
                format = "InPerson",
                requiredVenueFeatures = Array.Empty<string>(),
                equipmentWishes = Array.Empty<object>(),
                notes,
            },
        }, token);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var saved = await EventKit.JsonAsync(response);
        saved["aiStatus"]!.GetValue<string>().Should().Be("queued");
        return saved["workflowId"]!.GetValue<Guid>();
    }

    public async Task<JsonNode> RunAsync(Guid runId, string token) =>
        await EventKit.JsonAsync(await AuthApi.GetAsync(Client, $"/api/v1/ai/runs/{runId}", token));

    public async Task<Guid> DispatchIdAsync(Guid runId) =>
        await Fixture.Database.ScalarAsync<Guid>($"SELECT dispatch_id FROM ai_workflows WHERE id = '{runId}'");

    /// <summary>A service token; each argument can be set to something the API must refuse.</summary>
    public string ServiceToken(
        string? secret = null, string audience = ServiceTokens.ApiAudience, string issuer = ServiceTokens.AiIssuer,
        string subject = AiServiceIdentity.Subject, string scopes = "ai.read_context ai.submit_proposal",
        TimeSpan? lifetime = null, TimeSpan? age = null)
    {
        var issued = DateTime.UtcNow - (age ?? TimeSpan.Zero);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issued,
            NotBefore = issued,
            Expires = issued + (lifetime ?? TimeSpan.FromMinutes(2)),
            Subject = new ClaimsIdentity([new Claim("sub", subject), new Claim("scp", scopes)]),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret ?? Secret)), SecurityAlgorithms.HmacSha256),
        });
    }

    public async Task<HttpResponseMessage> ServiceAsync(HttpMethod method, string url, object? body = null, string? token = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? ServiceToken());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: AuthApi.Json);
        }

        return await Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> ProgressAsync(
        Guid runId, Guid dispatchId, string step, int percent, string state = "Succeeded", string? error = null, bool failRun = false) =>
        ServiceAsync(HttpMethod.Post, $"/api/v1/ai/runs/{runId}/progress",
            new { dispatchId, step, percent, state, error, failRun });

    /// <summary>Adds a planning section that passes every rule for <see cref="QueueRunAsync"/>'s event (4 hours, 80 guests); <paramref name="tweak"/> breaks it.</summary>
    public static JsonObject WithPlan(JsonObject proposal, Action<JsonObject>? tweak = null)
    {
        var plan = (JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(new
        {
            agenda = new[]
            {
                new { title = "Welcome", startOffsetMinutes = 0, durationMinutes = 30, description = (string?)null },
                new { title = "Main programme", startOffsetMinutes = 30, durationMinutes = 180, description = (string?)"Two sets and a break." },
            },
            tasks = new[] { new { title = "Confirm the hall", dueDaysBeforeEvent = 30, priority = "High" } },
            venueCriteria = new { minCapacity = 100, requiredFeatures = new[] { "Stage" }, preferredFeatures = Array.Empty<string>(), notes = (string?)null },
            equipmentNeeds = new[] { new { category = "Microphones", quantity = 4, notes = (string?)null } },
            budgetOutline = new
            {
                lines = new[]
                {
                    new { category = "Venue", description = "Hall hire", amount = "40000.00" },
                    new { category = "Catering", description = "Refreshments", amount = "20000.00" },
                },
                total = "60000.00",
                currency = "LKR",
            },
            assumptions = new[] { "Demo numbers." },
        }, AuthApi.Json)!;
        tweak?.Invoke(plan);
        proposal["plan"] = plan;
        return proposal;
    }

    /// <summary>Queues a run, dispatches it, and submits a proposal with a planning section.</summary>
    public async Task<(Guid EventId, Guid RunId, Guid ProposalId, string Organizer, HttpResponseMessage Response)> SubmitPlanAsync(
        Action<JsonObject>? tweak = null, string? organizer = null)
    {
        var (eventId, runId, token) = await QueueRunAsync(organizer);
        await DispatchAsync();
        var dispatchId = await DispatchIdAsync(runId);
        var body = WithPlan(await ProposalAsync(runId, dispatchId), tweak);
        var response = await ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var proposalId = (await EventKit.JsonAsync(response))["proposalId"]!.GetValue<Guid>();
        return (eventId, runId, proposalId, token, response);
    }

    /// <summary>A valid schema 1.0 proposal, using a seeded venue and equipment item.</summary>
    public async Task<JsonObject> ProposalAsync(Guid runId, Guid dispatchId)
    {
        var venue = await Fixture.Database.ScalarAsync<Guid>("SELECT id FROM venues WHERE is_active AND deleted_at IS NULL ORDER BY name LIMIT 1");
        var equipment = await Fixture.Database.ScalarAsync<Guid>("SELECT id FROM equipment WHERE is_active AND deleted_at IS NULL ORDER BY name LIMIT 1");
        var window = new { from = "2027-06-01T12:00:00Z", to = "2027-06-01T18:00:00Z" };
        return (JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(new
        {
            runId,
            dispatchId,
            schemaVersion = "1.0",
            requirements = new
            {
                expectedAttendance = 80, preferredWindow = window, durationHours = 4, format = "InPerson",
                requiredVenueFeatures = Array.Empty<string>(), budgetLimit = (string?)null, currency = (string?)null,
                summary = "A jazz evening for 80.",
            },
            venueOptions = new[]
            {
                new { venueId = venue, rank = 1, window, fitReasons = new[] { "Fits 80" }, conflicts = Array.Empty<string>(), priceEstimate = "1000.00", currency = "LKR" },
            },
            resourcePlan = new[] { new { equipmentId = equipment, quantity = 2, window, alternatives = Array.Empty<Guid>(), shortage = 0 } },
            costEstimate = new
            {
                lines = new[] { new { category = "Venue", description = "Hall", amount = "1000.00" } }, total = "1000.00", currency = "LKR",
            },
            risks = new[] { new { code = "DEMO", severity = "Warning", message = "Demo output." } },
            requiredApprovals = new[] { new { role = "EventApprover", minApprovals = 1, reason = "Every plan is reviewed." } },
            complianceFlags = Array.Empty<object>(),
        }, AuthApi.Json)!;
    }
}
