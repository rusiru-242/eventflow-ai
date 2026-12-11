using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace EventFlow.Api.Configuration;

/// <summary>
/// X-Forwarded-For/-Proto support, so the client IP (rate limiting, audit) is correct behind a reverse proxy.
/// Forwarded headers are trusted ONLY from loopback (the framework default) and from the proxies listed in
/// <c>ForwardedHeaders:KnownProxies</c> (IP addresses) and <c>ForwardedHeaders:KnownNetworks</c> (CIDR). Both lists
/// are empty by default; the hosting platform's proxy is added in Phase 19. Never trust every source: a client
/// could then fake its IP and bypass the rate limits.
/// </summary>
internal static class ForwardedHeadersConfiguration
{
    public static IServiceCollection AddConfiguredForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("ForwardedHeaders");
        var proxies = ReadList(section.GetSection("KnownProxies"));
        var networks = ReadList(section.GetSection("KnownNetworks"));

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = section.GetValue("ForwardLimit", 1);
            foreach (var proxy in proxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (var network in networks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        return services;
    }

    private static string[] ReadList(IConfigurationSection section) => section.GetChildren().Any()
        ? [.. section.GetChildren().Select(c => c.Value).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())]
        : [.. (section.Value ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
