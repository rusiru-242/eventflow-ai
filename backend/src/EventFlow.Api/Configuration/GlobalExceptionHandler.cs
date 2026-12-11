using EventFlow.Application.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.Api.Configuration;

/// <summary>
/// Converts unhandled exceptions into RFC 9457 ProblemDetails responses. Known database errors
/// (see <see cref="DatabaseProblemMapping"/>) get their own status and type.
/// Exception details are logged server-side and never returned to the client.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IDatabaseErrorClassifier databaseErrorClassifier,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var kind = databaseErrorClassifier.Classify(exception);
        var problem = DatabaseProblemMapping.For(kind);

        if (problem is null)
        {
            LogUnhandledException(logger, exception, httpContext.TraceIdentifier);
            problem = new DatabaseProblem(
                StatusCodes.Status500InternalServerError,
                "https://tools.ietf.org/html/rfc9110#section-15.6.1",
                "An unexpected error occurred.");
        }
        else if (problem.Status >= StatusCodes.Status500InternalServerError)
        {
            LogDatabaseProgrammingError(logger, exception, kind, httpContext.TraceIdentifier);
        }
        else
        {
            LogDatabaseConflict(logger, kind, httpContext.TraceIdentifier);
        }

        httpContext.Response.StatusCode = problem.Status;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = problem.Status,
                Title = problem.Title,
                Type = problem.Type,
            },
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception for request {TraceId}")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception, string traceId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Database rule violation {Kind} (programming error) for request {TraceId}")]
    private static partial void LogDatabaseProgrammingError(ILogger logger, Exception exception, DatabaseErrorKind kind, string traceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database rejected the request with {Kind} for request {TraceId}")]
    private static partial void LogDatabaseConflict(ILogger logger, DatabaseErrorKind kind, string traceId);
}
