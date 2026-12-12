using System.Text.Json;
using EventFlow.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.Api.Configuration;

/// <summary>ProblemDetails for domain errors (<see cref="ProblemException"/>) and malformed requests.</summary>
internal static class ProblemResults
{
    public static ProblemDetails Details(ProblemException problem)
    {
        var details = new ProblemDetails
        {
            Status = problem.Status,
            Type = DatabaseProblemMapping.TypePrefix + problem.Slug,
            Title = problem.Message,
        };
        foreach (var (key, value) in problem.Extensions)
        {
            // The standard members cannot be overridden by an extension of the same name.
            if (key is not ("type" or "title" or "status" or "detail" or "instance" or "traceId"))
            {
                details.Extensions[key] = value;
            }
        }

        return details;
    }

    public static IResult Result(ProblemException problem) => TypedResults.Problem(Details(problem));

    /// <summary>
    /// A request the framework could not bind: malformed JSON, a non-UTC time, an unknown enum name. The reason from
    /// the JSON reader is safe to return (it names the field, never echoes secrets the client did not send).
    /// </summary>
    public static ProblemDetails BadRequest(BadHttpRequestException exception)
    {
        var reason = exception.InnerException is JsonException json ? json.Message : exception.Message;
        return new ProblemDetails
        {
            Status = exception.StatusCode,
            Type = DatabaseProblemMapping.TypePrefix + ProblemTypes.BadRequest,
            Title = "The request could not be read.",
            Detail = reason,
        };
    }
}
