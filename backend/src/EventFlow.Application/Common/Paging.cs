namespace EventFlow.Application.Common;

/// <summary>
/// Paging convention for every list endpoint (docs/API_DOCUMENTATION.md "Conventions"): <c>page</c> starts at 1,
/// <c>pageSize</c> is 1–100 (default 20).
/// </summary>
public readonly record struct PageRequest(int Page, int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public int Skip => (Page - 1) * PageSize;

    /// <summary>Parses the query values; returns an error message for invalid input.</summary>
    public static bool TryCreate(int? page, int? pageSize, out PageRequest request, out string? error)
    {
        var p = page ?? 1;
        var size = pageSize ?? DefaultPageSize;
        if (p < 1 || size is < 1 or > MaxPageSize)
        {
            request = default;
            error = $"page must be 1 or more and pageSize between 1 and {MaxPageSize}.";
            return false;
        }

        request = new PageRequest(p, size);
        error = null;
        return true;
    }
}

/// <summary>The paging envelope: <c>{ items, page, pageSize, totalCount, totalPages }</c>.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages)
{
    public static PagedResponse<T> Create(IReadOnlyList<T> items, PageRequest request, int totalCount) =>
        new(items, request.Page, request.PageSize, totalCount,
            totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)request.PageSize));
}

/// <summary>
/// Sorting convention: <c>sort=field[:asc|desc]</c>, where <c>field</c> must be in the endpoint's allow-list
/// (case-insensitive). Without a sort the endpoint's default applies.
/// </summary>
public readonly record struct SortRequest(string Field, bool Descending)
{
    public static bool TryParse(
        string? value, IReadOnlyCollection<string> allowed, SortRequest fallback, out SortRequest sort, out string? error)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            sort = fallback;
            return true;
        }

        var parts = value.Split(':', 2, StringSplitOptions.TrimEntries);
        var field = allowed.FirstOrDefault(a => string.Equals(a, parts[0], StringComparison.OrdinalIgnoreCase));
        var direction = parts.Length == 2 ? parts[1].ToLowerInvariant() : "asc";
        if (field is null || direction is not ("asc" or "desc"))
        {
            sort = default;
            error = $"sort must be one of {string.Join(", ", allowed)}, optionally followed by :asc or :desc.";
            return false;
        }

        sort = new SortRequest(field, direction == "desc");
        return true;
    }
}
