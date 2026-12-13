using System.Globalization;
using System.Text.Json;

namespace EventFlow.Domain.Budgeting;

/// <summary>
/// The parsed <c>parameters</c> of a budget rule. Which fields are used depends on the rule type:
/// <list type="bullet">
/// <item><see cref="BudgetRuleType.TotalWithinLimit"/>: <c>{}</c> (sum of items ≤ the budget's total limit).</item>
/// <item><see cref="BudgetRuleType.CategoryShareMax"/>: <c>{"category":"Venue","maxPercent":50}</c>.</item>
/// <item><see cref="BudgetRuleType.ItemAmountMax"/>: <c>{"maxPercentOfTotal":40}</c>.</item>
/// <item><see cref="BudgetRuleType.ContingencyMin"/>: <c>{"category":"Other","minPercent":5}</c>.</item>
/// </list>
/// Percentages are numbers greater than 0 and at most 100 with at most two decimals. Unknown properties are errors.
/// </summary>
public sealed record BudgetRuleParameters(BudgetCategory? Category, decimal? Percent)
{
    private const string MaxPercent = "maxPercent";
    private const string MaxPercentOfTotal = "maxPercentOfTotal";
    private const string MinPercent = "minPercent";
    private const string CategoryField = "category";

    /// <summary>
    /// Parses and validates <paramref name="json"/> for <paramref name="type"/>. On failure the result is null and
    /// <paramref name="errors"/> maps field names (<c>parameters.maxPercent</c>, …) to messages.
    /// </summary>
    public static BudgetRuleParameters? Parse(BudgetRuleType type, string? json, out IReadOnlyDictionary<string, string[]> errors)
    {
        var problems = new Dictionary<string, string[]>(StringComparer.Ordinal);
        errors = problems;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        }
        catch (JsonException)
        {
            problems["parameters"] = ["The parameters must be a JSON object."];
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems["parameters"] = ["The parameters must be a JSON object."];
                return null;
            }

            var (allowed, percentName) = type switch
            {
                BudgetRuleType.TotalWithinLimit => (Array.Empty<string>(), null),
                BudgetRuleType.CategoryShareMax => (new[] { CategoryField, MaxPercent }, MaxPercent),
                BudgetRuleType.ItemAmountMax => (new[] { MaxPercentOfTotal }, MaxPercentOfTotal),
                BudgetRuleType.ContingencyMin => (new[] { CategoryField, MinPercent }, MinPercent),
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown rule type."),
            };

            foreach (var property in root.EnumerateObject())
            {
                if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                {
                    problems["parameters." + property.Name] = [$"'{property.Name}' is not a parameter of a {type} rule."];
                }
            }

            BudgetCategory? category = null;
            if (allowed.Contains(CategoryField, StringComparer.Ordinal))
            {
                category = ReadCategory(root, problems);
            }

            decimal? percent = null;
            if (percentName is not null)
            {
                percent = ReadPercent(root, percentName, problems);
            }

            return problems.Count == 0 ? new BudgetRuleParameters(category, percent) : null;
        }
    }

    /// <summary>Parses parameters that were validated when saved; throws if they are no longer valid.</summary>
    public static BudgetRuleParameters ParseValid(BudgetRuleType type, string? json) =>
        Parse(type, json, out var errors)
        ?? throw new InvalidOperationException("Invalid budget rule parameters: " + string.Join("; ", errors.SelectMany(e => e.Value)));

    private static BudgetCategory? ReadCategory(JsonElement root, Dictionary<string, string[]> problems)
    {
        const string key = "parameters." + CategoryField;
        if (!root.TryGetProperty(CategoryField, out var value))
        {
            problems[key] = ["The category is required."];
            return null;
        }

        if (value.ValueKind == JsonValueKind.String &&
            Enum.GetNames<BudgetCategory>().Contains(value.GetString(), StringComparer.Ordinal))
        {
            return Enum.Parse<BudgetCategory>(value.GetString()!);
        }

        problems[key] = ["The category must be one of: " + string.Join(", ", Enum.GetNames<BudgetCategory>()) + "."];
        return null;
    }

    private static decimal? ReadPercent(JsonElement root, string name, Dictionary<string, string[]> problems)
    {
        var key = "parameters." + name;
        if (!root.TryGetProperty(name, out var value))
        {
            problems[key] = [$"'{name}' is required."];
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var percent) &&
            percent > 0 && percent <= 100 && MoneyMath.HasAtMostTwoDecimals(percent))
        {
            return percent;
        }

        problems[key] = [$"'{name}' must be a number greater than 0 and at most 100, with at most two decimals."];
        return null;
    }

    /// <summary>The canonical JSON stored for these parameters (property names as documented).</summary>
    public static string ToJson(BudgetRuleType type, BudgetRuleParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var percent = parameters.Percent?.ToString(CultureInfo.InvariantCulture);
        return type switch
        {
            BudgetRuleType.TotalWithinLimit => "{}",
            BudgetRuleType.CategoryShareMax => $$"""{"category":"{{parameters.Category}}","maxPercent":{{percent}}}""",
            BudgetRuleType.ItemAmountMax => $$"""{"maxPercentOfTotal":{{percent}}}""",
            BudgetRuleType.ContingencyMin => $$"""{"category":"{{parameters.Category}}","minPercent":{{percent}}}""",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown rule type."),
        };
    }
}
