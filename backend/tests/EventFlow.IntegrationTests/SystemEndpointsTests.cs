using System.Net;
using System.Net.Http.Json;
using EventFlow.Api.Endpoints;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests;

/// <summary>The API with no database configured: it must still start and report its state honestly.</summary>
public class SystemEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Liveness_returns_200_without_a_database()
    {
        var response = await _client.GetAsync(new Uri("/health/live", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        body!.Status.Should().Be("Healthy");
    }

    [Theory]
    [InlineData("/health/ready")]
    [InlineData("/health")]
    public async Task Readiness_and_health_return_503_without_a_database_and_reveal_nothing(string path)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var json = await response.Content.ReadAsStringAsync();
        json.Should().Be("""{"status":"Unhealthy"}""");
    }

    [Fact]
    public async Task Ping_returns_ok_status_version_and_utc_timestamp()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);

        var response = await _client.GetAsync(new Uri("/api/v1/ping", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<PingResponse>();
        body.Should().NotBeNull();
        body!.Status.Should().Be("ok");
        body.Version.Should().NotBeNullOrWhiteSpace();
        body.TimestampUtc.Should().BeAfter(before).And.HaveOffset(TimeSpan.Zero);
    }

    [Fact]
    public async Task Ping_json_uses_camelCase_contract()
    {
        var json = await _client.GetStringAsync(new Uri("/api/v1/ping", UriKind.Relative));

        json.Should().Contain("\"status\":\"ok\"").And.Contain("\"version\":").And.Contain("\"timestampUtc\":");
    }

    [Fact]
    public async Task Unknown_api_version_is_not_served()
    {
        var response = await _client.GetAsync(new Uri("/api/v99/ping", UriKind.Relative));

        response.IsSuccessStatusCode.Should().BeFalse();
    }
}
