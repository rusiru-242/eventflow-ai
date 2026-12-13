using System.Security.Claims;
using Asp.Versioning;
using EventFlow.Api.Configuration;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Endpoints;

internal static class ApiGroups
{
    /// <summary>A route group under /api/v1 (URL-segment versioning, like the system endpoints).</summary>
    public static RouteGroupBuilder MapV1(this IEndpointRouteBuilder app, string prefix)
    {
        var versionSet = app.NewApiVersionSet().HasApiVersion(new ApiVersion(1, 0)).ReportApiVersions().Build();
        return app.MapGroup("/api/v{version:apiVersion}" + prefix)
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(new ApiVersion(1, 0));
    }

    /// <summary>The authenticated user's id (the endpoint requires authentication, so it is always present).</summary>
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(AuthClaims.Subject) ?? throw new InvalidOperationException("No authenticated user."));

    /// <summary>The login session of the access token; null for tokens issued before sessions were in them.</summary>
    public static Guid? SessionId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(AuthClaims.SessionId), out var id) ? id : null;
}

/// <summary>ProblemDetails results with EventFlow problem types.</summary>
internal static class Problems
{
    public static IResult Status(int status, string slug, string title) =>
        TypedResults.Problem(statusCode: status, title: title, type: DatabaseProblemMapping.TypePrefix + slug);

    public static IResult Unauthorized(string title) => Status(StatusCodes.Status401Unauthorized, "unauthorized", title);

    public static IResult NotFound(string title) => Status(StatusCodes.Status404NotFound, "not-found", title);

    public static IResult Conflict(string title) => Status(StatusCodes.Status409Conflict, "conflict", title);

    public static IResult Validation(FieldErrors errors) => TypedResults.ValidationProblem(errors);

    /// <summary>Maps a service result to 204 or the matching problem.</summary>
    public static IResult From(OperationResult result) => result.Outcome switch
    {
        OperationOutcome.Succeeded => TypedResults.NoContent(),
        OperationOutcome.NotFound => NotFound(result.Message ?? "Not found."),
        OperationOutcome.Conflict => Conflict(result.Message ?? "Conflict."),
        _ => Validation(result.Errors ?? FieldErrors.Of("request", result.Message ?? "Invalid request.")),
    };
}
