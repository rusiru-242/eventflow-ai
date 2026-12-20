using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>Per-IP fixed-window limits on the anonymous auth endpoints (the production defaults).</summary>
public class RateLimitTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Theory]
    [InlineData("/api/v1/auth/login", 10)]
    [InlineData("/api/v1/auth/register", 5)]
    [InlineData("/api/v1/auth/forgot-password", 3)]
    [InlineData("/api/v1/auth/refresh", 30)]
    public async Task Auth_endpoints_answer_429_with_Retry_After_once_the_limit_is_reached(string url, int limit)
    {
        await using var factory = fixture.CreateFactory(s =>
        {
            s["RateLimiting:Auth:LoginPerMinute"] = "10";
            s["RateLimiting:Auth:RegisterPerMinute"] = "5";
            s["RateLimiting:Auth:ForgotPasswordPerMinute"] = "3";
            s["RateLimiting:Auth:RefreshPerMinute"] = "30";
        });
        var client = fixture.Client(factory);
        object Body(int i) => new
        {
            email = $"rate-{i}-{Guid.NewGuid():N}@example.test",
            password = "Rate-Limit-Pass-1",
            firstName = "R",
            lastName = "L",
            refreshToken = "x",
        };

        for (var i = 0; i < limit; i++)
        {
            var allowed = await AuthApi.PostAsync(client, url, Body(i), mobile: true);
            allowed.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests, $"request {i + 1} of {limit}");
        }

        var rejected = await AuthApi.PostAsync(client, url, Body(limit), mobile: true);

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.Should().NotBeNull();
        rejected.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero).And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(1));
        var problem = await rejected.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(429);
        problem.Type.Should().EndWith("rate-limited");
    }

    [Theory]
    [InlineData("/api/v1/checkins/scan", "RateLimiting:CheckInsPerMinute")]
    [InlineData("/api/v1/events/00000000-0000-0000-0000-0000000000aa/budget-check/runs", "RateLimiting:AiRunStartsPerMinute")]
    [InlineData("/api/v1/events/00000000-0000-0000-0000-0000000000aa/venue-shortlist/runs", "RateLimiting:AiRunStartsPerMinute")]
    [InlineData("/api/v1/events/00000000-0000-0000-0000-0000000000aa/resource-proposal/runs", "RateLimiting:AiRunStartsPerMinute")]
    [InlineData("/api/v1/events/00000000-0000-0000-0000-0000000000aa/ai-workflow/stages", "RateLimiting:AiRunStartsPerMinute")]
    public async Task Check_in_and_AI_run_endpoints_are_limited_per_client(string url, string setting)
    {
        const int limit = 4;
        await using var factory = fixture.CreateFactory(s => s[setting] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var client = fixture.Client(factory);
        for (var i = 0; i < limit; i++)
        {
            (await AuthApi.PostAsync(client, url, new { })).StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests, $"request {i + 1} of {limit}");
        }

        var rejected = await AuthApi.PostAsync(client, url, new { });
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.Should().NotBeNull();
    }
}
