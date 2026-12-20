using System.Net;
using EventFlow.Api.Configuration;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EventFlow.UnitTests.Deployment;

/// <summary>The platform's proxy is trusted by network, nobody else is: the client IP and scheme come from X-Forwarded-* only for requests that arrive from it.</summary>
public class ForwardedHeadersTests
{
    private static async Task<HttpContext> RunAsync(Dictionary<string, string?> config, string remote, string forwardedFor, string proto)
    {
        var services = new ServiceCollection();
        services.AddConfiguredForwardedHeaders(new ConfigurationBuilder().AddInMemoryCollection(config).Build());
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>();
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, options);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Request.Headers["X-Forwarded-Proto"] = proto;
        await middleware.Invoke(context);
        return context;
    }

    [Fact]
    public async Task A_request_from_the_trusted_network_gets_the_forwarded_client_ip_and_scheme()
    {
        var context = await RunAsync(new() { ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8" }, "10.4.5.6", "203.0.113.9", "https");

        context.Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("203.0.113.9"));
        context.Request.Scheme.Should().Be("https");
        context.Request.IsHttps.Should().BeTrue();
    }

    [Fact]
    public async Task The_comma_form_of_the_environment_variable_works()
    {
        var context = await RunAsync(new() { ["ForwardedHeaders:KnownNetworks"] = "10.0.0.0/8, 172.16.0.0/12" }, "172.20.1.1", "198.51.100.20", "https");

        context.Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("198.51.100.20"));
    }

    [Fact]
    public async Task A_request_from_outside_the_trusted_network_cannot_fake_its_ip_or_scheme()
    {
        var context = await RunAsync(new() { ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8" }, "198.51.100.7", "203.0.113.9", "https");

        context.Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("198.51.100.7"));
        context.Request.IsHttps.Should().BeFalse();
    }

    [Fact]
    public async Task With_nothing_configured_only_loopback_is_trusted()
    {
        (await RunAsync([], "10.4.5.6", "203.0.113.9", "https")).Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("10.4.5.6"));
        (await RunAsync([], "127.0.0.1", "203.0.113.9", "https")).Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("203.0.113.9"));
    }

    [Fact]
    public async Task A_forwarded_chain_is_limited_to_one_hop()
    {
        var context = await RunAsync(new() { ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8" }, "10.4.5.6", "6.6.6.6, 203.0.113.9", "https");

        context.Connection.RemoteIpAddress.Should().Be(IPAddress.Parse("203.0.113.9"), "the entry the nearest trusted proxy appended wins; earlier, client-supplied entries are ignored");
    }
}
