using System.Globalization;
using EventFlow.Application.Common;
using Microsoft.Net.Http.Headers;

namespace EventFlow.Api.Configuration;

/// <summary>
/// Optimistic concurrency over HTTP. Responses carry a strong <c>ETag: "&lt;version&gt;"</c> taken from the row's
/// <c>xmin</c>. Writes that need it require <c>If-Match</c>: missing is 428, stale is 412.
/// </summary>
internal static class EntityTags
{
    public static string Format(string version) => $"\"{version}\"";

    public static void Set(HttpContext http, string version) => http.Response.Headers.ETag = Format(version);

    /// <summary>The version in <c>If-Match</c>; throws 428 if the header is missing and 412 if it is not one of ours.</summary>
    public static uint Required(HttpRequest request) =>
        Optional(request) ?? throw new ProblemException(StatusCodes.Status428PreconditionRequired, ProblemTypes.PreconditionRequired,
            "Send If-Match with the ETag from your last read of this record.");

    /// <summary>The version in <c>If-Match</c>, or null when there is none.</summary>
    public static uint? Optional(HttpRequest request)
    {
        var header = request.Headers[HeaderNames.IfMatch].ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var value = header.Trim();
        if (value.Length > 2 && value[0] == '"' && value[^1] == '"'
            && uint.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            return version;
        }

        // Weak tags, lists and "*" never match: the record is only written against the exact version that was read.
        throw new ProblemException(StatusCodes.Status412PreconditionFailed, ProblemTypes.PreconditionFailed,
            "If-Match does not match the current version of this record.");
    }
}
