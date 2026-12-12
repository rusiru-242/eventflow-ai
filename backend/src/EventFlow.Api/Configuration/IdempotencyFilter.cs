using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventFlow.Api.Endpoints;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Platform;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace EventFlow.Api.Configuration;

/// <summary>
/// <c>Idempotency-Key</c> for POSTs that must not run twice (docs/API_DOCUMENTATION.md, Conventions):
/// <list type="bullet">
/// <item>No key: 400 <c>idempotency-key-required</c>.</item>
/// <item>Same key and same request (method, path and body): the stored response is replayed with <c>Idempotent-Replayed: true</c>.</item>
/// <item>Same key, different request: 422 <c>idempotency-key-mismatch</c>.</item>
/// <item>Same key while the first request is still running: 409 <c>idempotency-in-flight</c>.</item>
/// </list>
/// Responses below 500, domain errors included, are stored for 24 hours. A 5xx or an exception releases the key so the
/// client can retry. Keys are scoped to the user.
/// </summary>
internal sealed class IdempotencyFilter<TBody>(IdempotencyStore store, IOptions<JsonOptions> jsonOptions) : IEndpointFilter
    where TBody : class
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";
    public const int MaxKeyLength = 100;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].ToString().Trim();
        if (key.Length == 0)
        {
            return Problem(400, ProblemTypes.IdempotencyKeyRequired, $"Send an {HeaderName} header (a unique value per operation, such as a UUID).");
        }

        if (key.Length > MaxKeyLength || key.Any(c => c is < '!' or > '~'))
        {
            return Problem(400, ProblemTypes.IdempotencyKeyRequired, $"{HeaderName} must be 1 to {MaxKeyLength} printable ASCII characters.");
        }

        var userId = http.User.UserId();
        var options = jsonOptions.Value.SerializerOptions;
        var endpoint = $"{http.Request.Method} {http.Request.Path}";
        var body = context.Arguments.OfType<TBody>().FirstOrDefault();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(endpoint + "\n" + JsonSerializer.Serialize(body, options)));
        var ct = http.RequestAborted;

        var begin = await store.BeginAsync(key, userId, endpoint, hash, ct);
        switch (begin.State)
        {
            case IdempotencyState.Mismatch:
                return Problem(422, ProblemTypes.IdempotencyKeyMismatch, $"This {HeaderName} was already used for a different request.");
            case IdempotencyState.InFlight:
                return Problem(409, ProblemTypes.IdempotencyInFlight, $"A request with this {HeaderName} is still being processed. Retry shortly.");
            case IdempotencyState.Replay:
                return Replay(http, begin.Status!.Value, begin.Body);
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch (ProblemException problem) when (problem.Status < 500)
        {
            result = ProblemResults.Result(problem);
        }
        catch
        {
            await store.AbandonAsync(key, userId, CancellationToken.None);
            throw;
        }

        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status >= 500)
        {
            await store.AbandonAsync(key, userId, CancellationToken.None);
            return result;
        }

        var stored = new JsonObject
        {
            ["location"] = LocationOf(result),
            ["body"] = result is IValueHttpResult { Value: { } value } ? JsonSerializer.SerializeToNode(value, value.GetType(), options) : null,
        };
        await store.CompleteAsync(key, userId, status, stored.ToJsonString(), CancellationToken.None);
        return result;
    }

    private static IResult Replay(HttpContext http, int status, string? storedJson)
    {
        http.Response.Headers[ReplayedHeader] = "true";
        var stored = storedJson is null ? null : JsonNode.Parse(storedJson);
        if (stored?["location"]?.GetValue<string>() is { } location)
        {
            http.Response.Headers.Location = location;
        }

        var body = stored?["body"];
        if (body is null)
        {
            return TypedResults.StatusCode(status);
        }

        var contentType = status >= 400 ? "application/problem+json" : "application/json";
        return TypedResults.Content(body.ToJsonString(), contentType, Encoding.UTF8, status);
    }

    /// <summary>The Location of a Created/Accepted result (they expose it as a property, not through an interface).</summary>
    private static string? LocationOf(object? result) =>
        result?.GetType().GetProperty("Location")?.GetValue(result) as string;

    private static IResult Problem(int status, string slug, string title) =>
        ProblemResults.Result(new ProblemException(status, slug, title));
}

internal static class IdempotencyFilterExtensions
{
    /// <summary>Requires an <c>Idempotency-Key</c>; <typeparamref name="TBody"/> is the request body that is hashed.</summary>
    public static RouteHandlerBuilder RequireIdempotencyKey<TBody>(this RouteHandlerBuilder builder)
        where TBody : class =>
        builder.AddEndpointFilter<IdempotencyFilter<TBody>>()
            .WithMetadata(RequiredHeaderMetadata.IdempotencyKey)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
}
