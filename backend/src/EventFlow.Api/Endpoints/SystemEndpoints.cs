using System.Reflection;
using Asp.Versioning;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EventFlow.Api.Endpoints;

public sealed record HealthResponse(string Status);

public sealed record PingResponse(string Status, string Version, DateTimeOffset TimestampUtc);

internal static class SystemEndpoints
{
    private static readonly string AppVersion = ResolveVersion();

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", GetHealthAsync)
            .WithName("GetHealth")
            .WithTags("System")
            .WithSummary("Liveness/health check (no authentication).")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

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

    private static async Task<IResult> GetHealthAsync(HealthCheckService healthCheckService, CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(cancellationToken);
        var body = new HealthResponse(report.Status.ToString());

        return report.Status == HealthStatus.Unhealthy
            ? TypedResults.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable)
            : TypedResults.Ok(body);
    }

    private static string ResolveVersion()
    {
        var assembly = typeof(SystemEndpoints).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }
}
