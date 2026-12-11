using System.Threading.RateLimiting;

namespace EventFlow.Api.Configuration;

internal static class RateLimitingConfiguration
{
    /// <summary>
    /// Registers the built-in rate limiter with a permissive global fixed-window policy per client IP.
    /// Limits are configurable via <c>RateLimiting:PermitLimit</c> and <c>RateLimiting:WindowSeconds</c>.
    /// Stricter, endpoint-specific policies (auth, check-in, AI) arrive in later phases.
    /// </summary>
    public static IServiceCollection AddConfiguredRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = configuration.GetValue("RateLimiting:PermitLimit", 1000);
        var windowSeconds = configuration.GetValue("RateLimiting:WindowSeconds", 60);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromSeconds(windowSeconds),
                        QueueLimit = 0,
                    }));
        });

        return services;
    }
}
