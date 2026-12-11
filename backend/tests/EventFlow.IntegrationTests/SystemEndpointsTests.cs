using System.Net;
using System.Net.Http.Json;
using EventFlow.Api.Endpoints;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EventFlow.IntegrationTests;

public class SystemEndpointsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Health_returns_200_with_healthy_status()
    {
        var response = await _client.GetAsync(new Uri("/health", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        body!.Status.Should().Be("Healthy");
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
