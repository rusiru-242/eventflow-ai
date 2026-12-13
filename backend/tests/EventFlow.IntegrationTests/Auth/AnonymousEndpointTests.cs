using System.Net;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>No endpoint is anonymous unless it is on the explicit allow-list; everything else needs a token.</summary>
public class AnonymousEndpointTests : IClassFixture<ApiFactory>
{
    private static readonly string[] AllowList =
    [
        "/health",
        "/health/ready",
        "/health/live",
        "/api/v{version:apiVersion}/ping",
        "/api/v{version:apiVersion}/auth/register",
        "/api/v{version:apiVersion}/auth/login",
        "/api/v{version:apiVersion}/auth/refresh",
        "/api/v{version:apiVersion}/auth/confirm-email",
        "/api/v{version:apiVersion}/auth/forgot-password",
        "/api/v{version:apiVersion}/auth/reset-password",
        "/api/v{version:apiVersion}/event-categories/",
        "/api/v{version:apiVersion}/events/public/",
        "/api/v{version:apiVersion}/events/public/{slug}",
        "/api/v{version:apiVersion}/contact/",
    ];

    private readonly ApiFactory _factory;

    public AnonymousEndpointTests(ApiFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient(); // start the host
    }

    private IReadOnlyList<RouteEndpoint> AllEndpoints() =>
        [.. _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];

    [Fact]
    public void Only_allow_listed_endpoints_are_anonymous()
    {
        var anonymous = AllEndpoints()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText)
            .Distinct()
            .ToList();

        anonymous.Should().BeSubsetOf(AllowList, "an endpoint was made anonymous without being added to the allow-list");
        anonymous.Should().BeEquivalentTo(AllowList, "every allow-listed endpoint exists and is anonymous");
    }

    [Fact]
    public void Every_other_endpoint_falls_under_the_authenticated_fallback_policy()
    {
        var options = _factory.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        options.FallbackPolicy.Should().NotBeNull();
        options.FallbackPolicy!.Requirements.Should().ContainSingle(r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);

        AllEndpoints().Count(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null).Should().BeGreaterThan(10);
    }

    [Theory]
    [InlineData("GET", "/api/v1/me")]
    [InlineData("PUT", "/api/v1/me/profile")]
    [InlineData("POST", "/api/v1/me/change-password")]
    [InlineData("POST", "/api/v1/auth/logout")]
    [InlineData("POST", "/api/v1/auth/logout-all")]
    [InlineData("GET", "/api/v1/users")]
    [InlineData("GET", "/api/v1/roles")]
    [InlineData("GET", "/api/v1/permissions")]
    [InlineData("POST", "/api/v1/users/00000000-0000-0000-0000-000000000001/lock")]
    [InlineData("POST", "/api/v1/event-categories")]
    [InlineData("POST", "/api/v1/events")]
    [InlineData("GET", "/api/v1/events/mine")]
    [InlineData("GET", "/api/v1/events/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/events/00000000-0000-0000-0000-000000000001/transitions")]
    [InlineData("POST", "/api/v1/events/00000000-0000-0000-0000-000000000001/registrations")]
    [InlineData("GET", "/api/v1/events/00000000-0000-0000-0000-000000000001/attendees")]
    [InlineData("GET", "/api/v1/me/tickets")]
    [InlineData("GET", "/api/v1/tickets/00000000-0000-0000-0000-000000000001/qr")]
    [InlineData("POST", "/api/v1/checkins/scan")]
    public async Task Protected_endpoints_answer_401_without_a_token(string method, string url)
    {
        using var client = _factory.CreateClient();
        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }
}
