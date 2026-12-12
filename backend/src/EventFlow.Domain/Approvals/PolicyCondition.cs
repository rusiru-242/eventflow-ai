using System.Text.Json;
using EventFlow.Domain.Budgeting;

namespace EventFlow.Domain.Approvals;

/// <summary>
/// The facts an approval policy condition can test. A null fact (no budget yet, no expected attendance, no dates)
/// makes every comparison on it false, <c>ne</c> included.
/// </summary>
public sealed record PolicyFacts(
    decimal? BudgetTotal,
    decimal? BudgetLimit,
    IReadOnlyDictionary<BudgetCategory, decimal>? CategoryTotals,
    int? ExpectedAttendance,
    string? CategorySlug,
    decimal? DurationHours);

public enum ConditionOp
{
    Eq,
    Ne,
    Gt,
    Gte,
    Lt,
    Lte,
    In,
}

/// <summary>One <c>{field, op, value}</c> comparison. Numeric fields carry <see cref="Numbers"/>, text fields <see cref="Texts"/>.</summary>
public sealed record ConditionClause(string Field, ConditionOp Op, IReadOnlyList<decimal> Numbers, IReadOnlyList<string> Texts);

/// <summary>
/// The approval policy condition DSL (pure). A condition is <c>{}</c> (always matches),
/// <c>{"all":[clause, …]}</c> (every clause) or <c>{"any":[clause, …]}</c> (at least one), where a clause is
/// <c>{"field":…, "op":…, "value":…}</c>:
/// <list type="bullet">
/// <item>Numeric fields: <c>budget.total</c>, <c>budget.limit</c>, <c>budget.categoryTotals.&lt;Category&gt;</c>,
/// <c>event.expectedAttendance</c>, <c>event.durationHours</c>; ops <c>eq ne gt gte lt lte</c> take a number,
/// <c>in</c> a non-empty array of numbers.</item>
/// <item>Text field: <c>event.categorySlug</c>; ops <c>eq ne</c> take a string, <c>in</c> a non-empty array of strings.
/// Comparison is ordinal (slugs are lower case).</item>
/// </list>
/// Unknown fields, ops, extra properties or wrongly typed values are validation errors when the policy is saved.
/// </summary>
public sealed class PolicyCondition
{
    public const string BudgetTotal = "budget.total";
    public const string BudgetLimit = "budget.limit";
    public const string CategoryTotalsPrefix = "budget.categoryTotals.";
    public const string ExpectedAttendance = "event.expectedAttendance";
    public const string CategorySlug = "event.categorySlug";
    public const string DurationHours = "event.durationHours";

    private static readonly string[] PlainNumericFields = [BudgetTotal, BudgetLimit, ExpectedAttendance, DurationHours];

    private PolicyCondition(bool matchAll, IReadOnlyList<ConditionClause> clauses)
    {
        MatchAll = matchAll;
        Clauses = clauses;
    }

    /// <summary>The condition <c>{}</c>.</summary>
    public static PolicyCondition Always { get; } = new(true, []);

    /// <summary>True for <c>all</c> (and for <c>{}</c>), false for <c>any</c>.</summary>
    public bool MatchAll { get; }

    public IReadOnlyList<ConditionClause> Clauses { get; }

    /// <summary>Every field name the DSL accepts.</summary>
    public static IEnumerable<string> Fields =>
        PlainNumericFields.Append(CategorySlug).Concat(Enum.GetNames<BudgetCategory>().Select(c => CategoryTotalsPrefix + c));

    public bool Matches(PolicyFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (Clauses.Count == 0)
        {
            return true;
        }

        return MatchAll ? Clauses.All(c => Matches(c, facts)) : Clauses.Any(c => Matches(c, facts));
    }

    /// <summary>
    /// Parses and validates <paramref name="json"/>. On failure the result is null and <paramref name="errors"/> maps
    /// paths (<c>condition</c>, <c>condition.all[0].op</c>, …) to messages.
    /// </summary>
    public static PolicyCondition? Parse(string? json, out IReadOnlyDictionary<string, string[]> errors)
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
            problems["condition"] = ["The condition must be a JSON object."];
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems["condition"] = ["The condition must be a JSON object."];
                return null;
            }

            var properties = root.EnumerateObject().ToList();
            if (properties.Count == 0)
            {
                return Always;
            }

            if (properties.Count != 1 || properties[0].Name is not ("all" or "any"))
            {
                problems["condition"] = ["The condition must be {} or have exactly one property, 'all' or 'any'."];
                return null;
            }

            var group = properties[0];
            var path = "condition." + group.Name;
            if (group.Value.ValueKind != JsonValueKind.Array || group.Value.GetArrayLength() == 0)
            {
                problems[path] = ["Must be a non-empty array of {field, op, value} conditions."];
                return null;
            }

            var clauses = new List<ConditionClause>();
            var index = 0;
            foreach (var element in group.Value.EnumerateArray())
            {
                if (ParseClause(element, $"{path}[{index}]", problems) is { } clause)
                {
                    clauses.Add(clause);
                }

                index++;
            }

            return problems.Count == 0 ? new PolicyCondition(group.Name == "all", clauses) : null;
        }
    }

    /// <summary>Parses a condition that was validated when saved; throws if it is no longer valid.</summary>
    public static PolicyCondition ParseValid(string? json) =>
        Parse(json, out var errors)
        ?? throw new InvalidOperationException("Invalid policy condition: " + string.Join("; ", errors.SelectMany(e => e.Value)));

    private static ConditionClause? ParseClause(JsonElement element, string path, Dictionary<string, string[]> problems)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems[path] = ["Each condition must be an object {field, op, value}."];
            return null;
        }

        var before = problems.Count;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name is not ("field" or "op" or "value"))
            {
                problems[$"{path}.{property.Name}"] = [$"'{property.Name}' is not allowed; use field, op and value."];
            }
        }

        string? field = null;
        if (!element.TryGetProperty("field", out var fieldElement) || fieldElement.ValueKind != JsonValueKind.String ||
            !Fields.Contains(fieldElement.GetString(), StringComparer.Ordinal))
        {
            problems[path + ".field"] = ["Unknown field. Use one of: " + string.Join(", ", Fields) + "."];
        }
        else
        {
            field = fieldElement.GetString();
        }

        ConditionOp? op = null;
        if (!element.TryGetProperty("op", out var opElement) || opElement.ValueKind != JsonValueKind.String ||
            !TryParseOp(opElement.GetString(), out var parsedOp))
        {
            problems[path + ".op"] = ["Unknown op. Use one of: eq, ne, gt, gte, lt, lte, in."];
        }
        else
        {
            op = parsedOp;
        }

        if (field is null || op is null)
        {
            return null;
        }

        var isText = field == CategorySlug;
        if (isText && op is not (ConditionOp.Eq or ConditionOp.Ne or ConditionOp.In))
        {
            problems[path + ".op"] = [$"'{field}' is text: use eq, ne or in."];
            return null;
        }

        if (!element.TryGetProperty("value", out var value))
        {
            problems[path + ".value"] = ["The value is required."];
            return null;
        }

        var items = op == ConditionOp.In
            ? value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0 ? value.EnumerateArray().ToList() : null
            : [value];
        if (items is null)
        {
            problems[path + ".value"] = ["'in' needs a non-empty array."];
            return null;
        }

        var numbers = new List<decimal>();
        var texts = new List<string>();
        foreach (var item in items)
        {
            if (isText && item.ValueKind == JsonValueKind.String)
            {
                texts.Add(item.GetString()!);
            }
            else if (!isText && item.ValueKind == JsonValueKind.Number && item.TryGetDecimal(out var number))
            {
                numbers.Add(number);
            }
            else
            {
                problems[path + ".value"] = [isText ? "The value must be a string (or strings for 'in')." : "The value must be a number (or numbers for 'in')."];
                return null;
            }
        }

        return problems.Count == before ? new ConditionClause(field, op.Value, numbers, texts) : null;
    }

    private static bool TryParseOp(string? text, out ConditionOp op)
    {
        (var ok, op) = text switch
        {
            "eq" => (true, ConditionOp.Eq),
            "ne" => (true, ConditionOp.Ne),
            "gt" => (true, ConditionOp.Gt),
            "gte" => (true, ConditionOp.Gte),
            "lt" => (true, ConditionOp.Lt),
            "lte" => (true, ConditionOp.Lte),
            "in" => (true, ConditionOp.In),
            _ => (false, ConditionOp.Eq),
        };
        return ok;
    }

    private static bool Matches(ConditionClause clause, PolicyFacts facts)
    {
        if (clause.Field == CategorySlug)
        {
            if (facts.CategorySlug is not { } slug)
            {
                return false;
            }

            return clause.Op switch
            {
                ConditionOp.Eq => string.Equals(slug, clause.Texts[0], StringComparison.Ordinal),
                ConditionOp.Ne => !string.Equals(slug, clause.Texts[0], StringComparison.Ordinal),
                ConditionOp.In => clause.Texts.Contains(slug, StringComparer.Ordinal),
                _ => false,
            };
        }

        if (NumericFact(clause.Field, facts) is not { } actual)
        {
            return false;
        }

        return clause.Op switch
        {
            ConditionOp.Eq => actual == clause.Numbers[0],
            ConditionOp.Ne => actual != clause.Numbers[0],
            ConditionOp.Gt => actual > clause.Numbers[0],
            ConditionOp.Gte => actual >= clause.Numbers[0],
            ConditionOp.Lt => actual < clause.Numbers[0],
            ConditionOp.Lte => actual <= clause.Numbers[0],
            ConditionOp.In => clause.Numbers.Contains(actual),
            _ => false,
        };
    }

    private static decimal? NumericFact(string field, PolicyFacts facts)
    {
        if (field.StartsWith(CategoryTotalsPrefix, StringComparison.Ordinal))
        {
            var category = Enum.Parse<BudgetCategory>(field[CategoryTotalsPrefix.Length..]);
            return facts.CategoryTotals is { } totals ? totals.GetValueOrDefault(category) : null;
        }

        return field switch
        {
            BudgetTotal => facts.BudgetTotal,
            BudgetLimit => facts.BudgetLimit,
            ExpectedAttendance => facts.ExpectedAttendance,
            DurationHours => facts.DurationHours,
            _ => null,
        };
    }
}

/// <summary>Approval routing: the first active policy for the path, by sort order (then name, then id), whose condition matches.</summary>
public static class ApprovalPolicySelector
{
    public static ApprovalPolicy? Select(IEnumerable<ApprovalPolicy> policies, ApprovalAppliesTo appliesTo, PolicyFacts facts)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(facts);
        return policies
            .Where(p => p.IsActive && p.AppliesTo == appliesTo)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id)
            .FirstOrDefault(p => PolicyCondition.ParseValid(p.Condition).Matches(facts));
    }
}
