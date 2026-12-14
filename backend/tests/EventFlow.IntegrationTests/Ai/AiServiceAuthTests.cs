using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>Service tokens and user tokens never stand in for each other, and the context carries no personal data.</summary>
public class AiServiceAuthTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Rules = "/api/v1/ai/context/budget-rules";

    [Fact]
    public async Task Only_a_well_formed_service_token_reaches_the_service_endpoints()
    {
        await using var ai = new AiKit(fixture);
        async Task<HttpStatusCode> CallAsync(string token) => (await ai.ServiceAsync(HttpMethod.Get, Rules, token: token)).StatusCode;

        (await CallAsync(ai.ServiceToken())).Should().Be(HttpStatusCode.OK);
        (await CallAsync(ai.ServiceToken(secret: ai.PreviousSecret))).Should().Be(HttpStatusCode.OK, "rotation accepts the old secret");

        var refused = new Dictionary<string, string>
        {
            ["wrong key"] = ai.ServiceToken(secret: new string('x', 64)),
            ["wrong audience"] = ai.ServiceToken(audience: "eventflow-ai-service"),
            ["wrong issuer"] = ai.ServiceToken(issuer: "someone"),
            ["wrong subject"] = ai.ServiceToken(subject: "someone"),
            ["expired"] = ai.ServiceToken(age: TimeSpan.FromMinutes(10)),
            ["long-lived"] = ai.ServiceToken(lifetime: TimeSpan.FromHours(1)),
            ["user token"] = await ai.Kit.TokenAsync(EventKit.Admin),
        };
        foreach (var (why, token) in refused)
        {
            (await CallAsync(token)).Should().Be(HttpStatusCode.Unauthorized, why);
        }

        (await CallAsync(ai.ServiceToken(scopes: "ai.submit_proposal"))).Should().Be(HttpStatusCode.Forbidden, "the scope is required");
    }

    [Theory]
    [InlineData("GET", "/api/v1/me")]
    [InlineData("GET", "/api/v1/ai/runs")]
    [InlineData("GET", "/api/v1/events/mine")]
    [InlineData("GET", "/api/v1/approvals")]
    [InlineData("POST", "/api/v1/proposals/00000000-0000-0000-0000-0000000000aa/execute")]
    public async Task A_service_token_does_not_work_on_human_endpoints(string method, string url)
    {
        await using var ai = new AiKit(fixture);
        (await ai.ServiceAsync(new HttpMethod(method), url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_a_configured_secret_every_service_token_is_refused()
    {
        await using var ai = new AiKit(fixture);
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, Rules);
        request.Headers.Authorization = new("Bearer", ai.ServiceToken());

        (await client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_context_is_limited_to_events_with_an_active_run_and_names_nobody()
    {
        await using var ai = new AiKit(fixture);
        var organizer = await ai.Kit.TokenAsync(EventKit.Organizer);
        var idle = (await ai.Kit.CreateEventAsync(organizer))["id"]!.GetValue<Guid>();
        await EventKit.ShouldBeProblemAsync(await ai.ServiceAsync(HttpMethod.Get, $"/api/v1/ai/context/events/{idle}"),
            HttpStatusCode.NotFound, "not-found");

        var (eventId, _, _) = await ai.QueueRunAsync(organizer,
            notes: "Ask Nimal at nimal@example.test or +94 77 123 4567 about access.");
        var response = await ai.ServiceAsync(HttpMethod.Get, $"/api/v1/ai/context/events/{eventId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        text.Should().Contain("[email]").And.Contain("[phone]").And.Contain("2027-06-01T12:00:00Z")
            .And.NotContain("example.test").And.NotContain("123 4567").And.NotContain("@eventflow.test")
            .And.NotContain("organizer", "no organizer fields are sent").And.NotContain("attendees");

        foreach (var url in new[]
                 {
                     "/api/v1/ai/context/venues?from=2027-06-01T12:00:00Z&to=2027-06-01T18:00:00Z&minCapacity=10",
                     "/api/v1/ai/context/equipment?from=2027-06-01T12:00:00Z&to=2027-06-01T18:00:00Z",
                 })
        {
            var catalogue = await ai.ServiceAsync(HttpMethod.Get, url);
            catalogue.StatusCode.Should().Be(HttpStatusCode.OK, url);
            (await catalogue.Content.ReadAsStringAsync()).Should().NotContain("manager").And.NotContain("@");
        }
    }
}
