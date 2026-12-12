using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EventFlow.Api.Configuration;

/// <summary>
/// The API's time rule: every timestamp is UTC ISO-8601 with an explicit <c>Z</c> or <c>+00:00</c>. Input without an
/// offset, or with any other offset, is rejected (400) instead of being guessed at; output is always written with <c>Z</c>.
/// </summary>
internal static class UtcDateTime
{
    public const string Rule = "Times must be UTC ISO-8601 with a 'Z' or '+00:00' offset, for example 2027-03-01T09:30:00Z.";

    public static bool TryParse(string? text, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40 || !HasUtcDesignator(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            || parsed.Offset != TimeSpan.Zero)
        {
            return false;
        }

        value = parsed.UtcDateTime;
        return true;
    }

    private static bool HasUtcDesignator(string text) =>
        text.EndsWith('Z') || text.EndsWith('z') || text.EndsWith("+00:00", StringComparison.Ordinal);
}

internal sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String || !UtcDateTime.TryParse(reader.GetString(), out var value))
        {
            throw new JsonException(UtcDateTime.Rule);
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value,
        });
}

internal static class JsonConfiguration
{
    /// <summary>UTC-only timestamps and enums as their names (<c>"Published"</c>), for requests, responses and OpenAPI.</summary>
    public static void Apply(JsonSerializerOptions options)
    {
        options.Converters.Add(new UtcDateTimeJsonConverter());
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    }

    public static IServiceCollection AddConfiguredJson(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(o => Apply(o.SerializerOptions));
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => Apply(o.JsonSerializerOptions));

        // Malformed bodies and query values become BadHttpRequestException, which GlobalExceptionHandler turns into a
        // 400 problem with the reason, in every environment (the default only throws in Development).
        services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        return services;
    }
}
