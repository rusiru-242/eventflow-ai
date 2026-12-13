using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Configuration;

/// <summary>
/// The web app reads a few response headers across origins: ETag and Location (editing), Idempotent-Replayed,
/// Content-Disposition (the file name of the attendee CSV export) and Retry-After (the "try again in" of a 429).
/// </summary>
public class CorsConfigurationTests
{
    private const string Origin = "https://app.example.test";

    [Fact]
    public async Task A_configured_origin_may_read_the_headers_the_web_app_needs()
    {
        await using var factory = new ApiFactory();
        factory.Settings["Cors:AllowedOrigins:0"] = Origin;
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/ping", UriKind.Relative));
        request.Headers.Add("Origin", Origin);
        var response = await client.SendAsync(request);

        response.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal(Origin);
        var exposed = string.Join(',', response.Headers.GetValues("Access-Control-Expose-Headers"))
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        exposed.Should().Contain(["ETag", "Location", "Idempotent-Replayed", "Content-Disposition", "Retry-After"]);
    }

    [Fact]
    public async Task Another_origin_gets_no_cors_headers()
    {
        await using var factory = new ApiFactory();
        factory.Settings["Cors:AllowedOrigins:0"] = Origin;
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/ping", UriKind.Relative));
        request.Headers.Add("Origin", "https://evil.example.test");
        var response = await client.SendAsync(request);

        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }
}
