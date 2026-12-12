using EventFlow.Api.Configuration;
using EventFlow.Application.Common;

namespace EventFlow.Api.Endpoints;

/// <summary>Query-string parsing shared by list endpoints. Invalid values are a 400 validation problem.</summary>
internal static class QueryParams
{
    public const int MaxSearch = 200;

    public static PageRequest Page(int? page, int? pageSize) =>
        PageRequest.TryCreate(page, pageSize, out var request, out var error)
            ? request
            : throw ProblemException.Validation("page", error!);

    public static SortRequest Sort(string? value, IReadOnlyCollection<string> allowed, SortRequest fallback) =>
        SortRequest.TryParse(value, allowed, fallback, out var sort, out var error)
            ? sort
            : throw ProblemException.Validation("sort", error!);

    public static DateTime? Utc(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? null
        : UtcDateTime.TryParse(value, out var parsed) ? parsed
        : throw ProblemException.Validation(name, UtcDateTime.Rule);

    public static string? Search(string? value, string name = "q") =>
        value is { Length: > MaxSearch } ? throw ProblemException.Validation(name, $"{name} must be at most {MaxSearch} characters.") : value;

    public static TEnum? Enum<TEnum>(string? value, string name)
        where TEnum : struct, System.Enum =>
        string.IsNullOrWhiteSpace(value) ? null
        : System.Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed) && !int.TryParse(value, out _)
            ? parsed
            : throw ProblemException.Validation(name, $"{name} must be one of {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
}
