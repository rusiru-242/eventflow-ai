using EventFlow.Api.Auth;
using EventFlow.Infrastructure.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EventFlow.UnitTests.Deployment;

/// <summary>The refresh cookie: Strict and host-only by default, SameSite=None / a shared domain only by explicit configuration, Secure in every case but local http.</summary>
public class RefreshCookieTests
{
    private sealed class Env(string name) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "x";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = "/";

        public string EnvironmentName { get; set; } = name;

        public string ContentRootPath { get; set; } = "/";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static string SetCookie(string environment, RefreshCookieOptions? options, bool https, bool mobile = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(new Env(environment));
        if (options is not null)
        {
            services.AddSingleton(Options.Create(options));
        }

        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        context.Request.Scheme = https ? "https" : "http";
        if (mobile)
        {
            context.Request.Headers["X-Client"] = "mobile";
        }

        RefreshTokenTransport.Issue(context, new AuthSession("a", DateTimeOffset.UtcNow.AddMinutes(15), "refresh-value", DateTimeOffset.UtcNow.AddDays(14)));
        return context.Response.Headers.SetCookie.ToString();
    }

    [Fact]
    public void The_default_is_strict_secure_httponly_path_limited_and_host_only()
    {
        var header = SetCookie("Production", new RefreshCookieOptions(), https: true).ToLowerInvariant();

        header.Should().Contain("httponly").And.Contain("secure").And.Contain("samesite=strict").And.Contain("path=/api/v1/auth").And.NotContain("domain=");
    }

    [Fact]
    public void Without_configured_options_the_cookie_is_still_strict()
    {
        SetCookie("Production", null, https: true).ToLowerInvariant().Should().Contain("samesite=strict").And.Contain("secure");
    }

    [Fact]
    public void SameSite_None_and_a_shared_domain_apply_only_when_configured_and_force_Secure()
    {
        var header = SetCookie("Production", new RefreshCookieOptions { SameSite = "None", Domain = "example.org" }, https: true).ToLowerInvariant();

        header.Should().Contain("samesite=none").And.Contain("secure").And.Contain("domain=example.org").And.Contain("httponly");
    }

    [Fact]
    public void Plain_http_is_allowed_only_in_Development_with_Strict()
    {
        SetCookie("Development", new RefreshCookieOptions(), https: false).ToLowerInvariant().Should().NotContain("secure");
        SetCookie("Production", new RefreshCookieOptions(), https: false).ToLowerInvariant().Should().Contain("secure");
        SetCookie("Development", new RefreshCookieOptions { SameSite = "None" }, https: false).ToLowerInvariant().Should().Contain("secure");
    }

    [Fact]
    public void Mobile_clients_get_no_cookie()
    {
        SetCookie("Production", new RefreshCookieOptions(), https: true, mobile: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Strict", "", true)]
    [InlineData("lax", "", true)]
    [InlineData("NONE", "example.org", true)]
    [InlineData("Maybe", "", false)]
    [InlineData("Strict", "https://example.org", false)]
    [InlineData("Strict", "example.org:443", false)]
    public void Options_validation(string sameSite, string domain, bool valid)
    {
        new RefreshCookieOptions { SameSite = sameSite, Domain = domain }.Validate().Should().Match<string?>(r => (r == null) == valid);
    }
}
