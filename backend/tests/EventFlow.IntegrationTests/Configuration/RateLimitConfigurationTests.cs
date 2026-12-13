using System.Net;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Configuration;

/// <summary>
/// The test host raises the global per-IP limit (the concurrency tests send thousands of requests a minute from one
/// client). This proves the raise lives only in the test host: the API started with its own configuration still
/// answers 429 after 1000 requests in a minute.
/// </summary>
public class RateLimitConfigurationTests
{
    private const int ApiPermitLimit = 1000;

    [Fact]
    public async Task The_api_keeps_its_own_global_limit_of_1000_requests_a_minute()
    {
        await using var factory = new ApiFactory { KeepApiRateLimits = true };
        using var client = factory.CreateClient();

        factory.Services.GetRequiredService<IConfiguration>().GetValue<int>("RateLimiting:PermitLimit").Should().Be(ApiPermitLimit);
        for (var i = 0; i < ApiPermitLimit; i++)
        {
            var allowed = await client.GetAsync(new Uri("/api/v1/ping", UriKind.Relative));
            allowed.StatusCode.Should().Be(HttpStatusCode.OK, $"request {i + 1} of {ApiPermitLimit}");
        }

        var rejected = await client.GetAsync(new Uri("/api/v1/ping", UriKind.Relative));
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.Should().NotBeNull();
    }

    [Fact]
    public async Task Only_the_test_host_raises_the_limit()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        factory.Services.GetRequiredService<IConfiguration>().GetValue<int>("RateLimiting:PermitLimit")
            .Should().Be(ApiFactoryBase.TestHostPermitLimit);
        for (var i = 0; i <= ApiPermitLimit; i++)
        {
            var response = await client.GetAsync(new Uri("/api/v1/ping", UriKind.Relative));
            response.StatusCode.Should().Be(HttpStatusCode.OK, $"request {i + 1} is within the test host's limit");
        }
    }
}
