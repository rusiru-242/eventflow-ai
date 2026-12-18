using System.Net;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests;

/// <summary>Security headers on API responses, including errors, and a Swagger UI policy that still lets it load.</summary>
public class SecurityHeadersTests : IClassFixture<SecurityHeadersTests.SwaggerApiFactory>
{
    private readonly HttpClient _client;

    public SecurityHeadersTests(SwaggerApiFactory factory) => _client = factory.CreateClient();

    public sealed class SwaggerApiFactory : ApiFactoryBase
    {
        public SwaggerApiFactory() : base(string.Empty) => Settings["Swagger:Enabled"] = "true";
    }

    [Theory]
    [InlineData("/api/v1/ping", HttpStatusCode.OK)]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/api/v1/me", HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/does-not-exist", HttpStatusCode.Unauthorized)] // fallback policy: unknown paths need sign-in too
    public async Task Api_responses_carry_the_security_headers(string path, HttpStatusCode expected)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.Should().Be(expected);
        Header(response, "X-Content-Type-Options").Should().Be("nosniff");
        Header(response, "X-Frame-Options").Should().Be("DENY");
        Header(response, "Referrer-Policy").Should().Be("no-referrer");
        Header(response, "Content-Security-Policy")
            .Should().Be("default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
    }

    [Fact]
    public async Task Permissions_policy_is_sent_and_signed_in_responses_are_not_cacheable()
    {
        using var anonymous = await _client.GetAsync(new Uri("/api/v1/ping", UriKind.Relative));
        Header(anonymous, "Permissions-Policy").Should().Contain("camera=()").And.Contain("microphone=()").And.Contain("geolocation=()");

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/me", UriKind.Relative));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "x");
        using var signedIn = await _client.SendAsync(request);
        Header(signedIn, "Cache-Control").Should().Contain("no-store");
    }

    [Fact]
    public async Task Hsts_is_sent_on_https_requests_outside_development_and_never_on_plain_http()
    {
        using var https = await _client.GetAsync(new Uri("https://api.example.test/api/v1/ping"));
        Header(https, "Strict-Transport-Security").Should().Contain("max-age=31536000").And.Contain("includeSubDomains");

        using var http = await _client.GetAsync(new Uri("http://api.example.test/api/v1/ping"));
        Header(http, "Strict-Transport-Security").Should().BeEmpty("HSTS over plain HTTP would be ignored and is not sent");
    }

    [Fact]
    public async Task Swagger_ui_gets_a_policy_that_allows_its_own_assets_only()
    {
        var page = await _client.GetAsync(new Uri("/swagger/index.html", UriKind.Relative));
        var json = await _client.GetAsync(new Uri("/swagger/v1/swagger.json", UriKind.Relative));

        page.StatusCode.Should().Be(HttpStatusCode.OK);
        json.StatusCode.Should().Be(HttpStatusCode.OK);
        var csp = Header(page, "Content-Security-Policy");
        csp.Should().Contain("default-src 'self'").And.Contain("script-src 'self'").And.Contain("frame-ancestors 'none'");
        csp.Should().NotContain("*").And.NotContain("http:").And.NotContain("https:");
        Header(page, "X-Content-Type-Options").Should().Be("nosniff");

        // Every script and stylesheet the page references is served from this origin.
        var html = await page.Content.ReadAsStringAsync();
        html.Should().NotContain("src=\"http").And.NotContain("href=\"http");
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(",", values)
            : string.Empty;
}
