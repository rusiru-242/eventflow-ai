using System.Reflection;
using Asp.Versioning;
using EventFlow.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EventFlow.Api.Endpoints;

public sealed record HealthResponse(string Status);

public sealed record PingResponse(string Status, string Version, DateTimeOffset TimestampUtc);

internal static class SystemEndpoints
{
    private static readonly string AppVersion = ResolveVersion();

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        MapHealth(app, "/health", "GetHealth", "Overall health, including the database (no authentication).", _ => true);
        MapHealth(app, "/health/ready", "GetReadiness", "Readiness: can the API serve requests (database reachable)?",
            check => check.Tags.Contains(DatabaseHealthCheck.Tag));
        MapHealth(app, "/health/live", "GetLiveness", "Liveness: the process is running. Does not touch the database.", _ => false);

        var versionSet = app.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(1, 0))
            .ReportApiVersions()
            .Build();

        var v1 = app.MapGroup("/api/v{version:apiVersion}")
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(new ApiVersion(1, 0));

        v1.MapGet("/ping", (TimeProvider timeProvider) =>
                TypedResults.Ok(new PingResponse("ok", AppVersion, timeProvider.GetUtcNow())))
            .WithName("Ping")
            .WithTags("System")
            .WithSummary("Returns API status, version and the current UTC time.")
            .AllowAnonymous();

        return app;
    }

    private static void MapHealth(
        IEndpointRouteBuilder app, string pattern, string name, string summary, Func<HealthCheckRegistration, bool> predicate)
    {
        app.MapGet(pattern, async (HealthCheckService healthCheckService, CancellationToken cancellationToken) =>
            {
                // Only the overall status is returned: check descriptions and exceptions stay server-side.
                var report = await healthCheckService.CheckHealthAsync(predicate, cancellationToken);
                var body = new HealthResponse(report.Status.ToString());

                return report.Status == HealthStatus.Unhealthy
                    ? Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable)
                    : Results.Ok(body);
            })
            .WithName(name)
            .WithTags("System")
            .WithSummary(summary)
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();
    }

    private static string ResolveVersion()
    {
        var assembly = typeof(SystemEndpoints).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }
}
