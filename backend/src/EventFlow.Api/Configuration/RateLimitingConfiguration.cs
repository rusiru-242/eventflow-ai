using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EventFlow.Api.Configuration;

/// <summary>Named rate-limiting policies for the anonymous auth endpoints (per client IP, fixed window).</summary>
internal static class RateLimitPolicies
{
    public const string Login = "auth-login";
    public const string Register = "auth-register";
    public const string ForgotPassword = "auth-forgot-password";
    public const string Refresh = "auth-refresh";
    public const string Contact = "contact";
    public const string NotificationsHub = "notifications-hub";
    public const string AttendeeExport = "attendee-export";
    public const string AuditExport = "audit-export";
    public const string Devices = "devices";
    public const string CheckIn = "check-in";
    public const string AiRuns = "ai-runs";
}

internal static class RateLimitingConfiguration
{
    /// <summary>
    /// A permissive global fixed-window limit per client IP (<c>RateLimiting:PermitLimit</c> per
    /// <c>RateLimiting:WindowSeconds</c>) plus stricter per-minute limits for the auth endpoints
    /// (<c>RateLimiting:Auth:*PerMinute</c>). Rejections are 429 ProblemDetails with a Retry-After header.
    /// The client IP is the forwarded one only when the request came through a trusted proxy (ForwardedHeaders).
    /// </summary>
    public static IServiceCollection AddConfiguredRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = configuration.GetValue("RateLimiting:PermitLimit", 1000);
        var windowSeconds = configuration.GetValue("RateLimiting:WindowSeconds", 60);
        var auth = configuration.GetSection("RateLimiting:Auth");

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => Window(permitLimit, TimeSpan.FromSeconds(windowSeconds))));

            AddPerMinute(options, RateLimitPolicies.Login, auth.GetValue("LoginPerMinute", 10));
            AddPerMinute(options, RateLimitPolicies.Register, auth.GetValue("RegisterPerMinute", 5));
            AddPerMinute(options, RateLimitPolicies.ForgotPassword, auth.GetValue("ForgotPasswordPerMinute", 3));
            AddPerMinute(options, RateLimitPolicies.Refresh, auth.GetValue("RefreshPerMinute", 30));
            AddPerMinute(options, RateLimitPolicies.Contact, configuration.GetValue("RateLimiting:ContactPerMinute", 3));
            // Hub negotiations and connections per IP (a reconnect loop or a misbehaving client cannot open thousands).
            AddPerMinute(options, RateLimitPolicies.NotificationsHub, configuration.GetValue("RateLimiting:HubConnectionsPerMinute", 60));
            // Attendee exports per IP (a CSV of every registration is the costliest read we serve). The limiter runs before
            // authentication, so it cannot partition by user.
            AddPerMinute(options, RateLimitPolicies.AttendeeExport, configuration.GetValue("RateLimiting:AttendeeExportsPerMinute", 5));

            AddPerMinute(options, RateLimitPolicies.AuditExport, configuration.GetValue("RateLimiting:AuditExportsPerMinute", 3));
            // Push registrations per IP (an app registers once per start and on token changes).
            AddPerMinute(options, RateLimitPolicies.Devices, configuration.GetValue("RateLimiting:DeviceChangesPerMinute", 20));

            // QR scans per IP: a door team scans a few per second at most, a guessing script far more. Staff at one door share an IP, so it is generous.
            AddPerMinute(options, RateLimitPolicies.CheckIn, configuration.GetValue("RateLimiting:CheckInsPerMinute", 240));
            // Starting an AI run, stage or planning request per IP (each queues paid model work; the per-event daily cap and the per-user quota still apply).
            AddPerMinute(options, RateLimitPolicies.AiRuns, configuration.GetValue("RateLimiting:AiRunStartsPerMinute", 30));

            options.OnRejected = async (context, cancellationToken) =>
            {
                var response = context.HttpContext.Response;
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? (int)Math.Ceiling(wait.TotalSeconds)
                    : 60;
                response.Headers.RetryAfter = Math.Max(1, retryAfter).ToString(CultureInfo.InvariantCulture);
                response.StatusCode = StatusCodes.Status429TooManyRequests;

                var problemDetails = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemDetails.TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Type = DatabaseProblemMapping.TypePrefix + "rate-limited",
                        Title = "Too many requests. Try again later.",
                    },
                });
            };
        });

        return services;
    }

    private static void AddPerMinute(RateLimiterOptions options, string policy, int permits) =>
        options.AddPolicy(policy, context =>
            RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => Window(permits, TimeSpan.FromMinutes(1))));

    private static FixedWindowRateLimiterOptions Window(int permits, TimeSpan window) => new()
    {
        PermitLimit = permits,
        Window = window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    private static string ClientKey(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
