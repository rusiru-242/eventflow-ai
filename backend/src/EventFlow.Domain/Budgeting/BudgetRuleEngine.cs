using System.Globalization;

namespace EventFlow.Domain.Budgeting;

/// <summary>The outcome of one rule: <see cref="Details"/> holds the numbers behind the message (money and percentages as strings).</summary>
public sealed record RuleResult(
    string RuleCode,
    string RuleName,
    BudgetRuleType RuleType,
    RuleSeverity Severity,
    bool Passed,
    string Message,
    IReadOnlyDictionary<string, string> Details);

/// <summary>All rule outcomes for one budget snapshot.</summary>
public sealed record BudgetEvaluation(IReadOnlyList<RuleResult> Results)
{
    public IEnumerable<RuleResult> BlockingFailures => Results.Where(r => !r.Passed && r.Severity == RuleSeverity.Blocking);

    public IEnumerable<RuleResult> Warnings => Results.Where(r => !r.Passed && r.Severity == RuleSeverity.Warning);

    public bool HasBlockingFailures => BlockingFailures.Any();
}

/// <summary>
/// The budget rule engine (pure and deterministic; shared with the AI validator in Phase 16). It evaluates the
/// active rules, in code order, against a <see cref="BudgetSnapshot"/>. With T = the sum of the active lines:
/// <list type="bullet">
/// <item><b>TotalWithinLimit</b> passes when T ≤ the total limit (exactly at the limit passes).</item>
/// <item><b>CategoryShareMax</b> passes when the category total ≤ maxPercent % of T.</item>
/// <item><b>ItemAmountMax</b> passes when every line ≤ maxPercentOfTotal % of T.</item>
/// <item><b>ContingencyMin</b> passes when the category total ≥ minPercent % of T.</item>
/// </list>
/// The share rules compare <c>part × 100</c> with <c>percent × T</c>, so there is no rounding at the boundary. When T is
/// 0 (an empty budget or only zero-cost lines) there is nothing to share out, and the share rules pass.
/// </summary>
public static class BudgetRuleEngine
{
    public static BudgetEvaluation Evaluate(IEnumerable<BudgetRule> rules, BudgetSnapshot budget)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(budget);
        var results = rules.Where(r => r.IsActive)
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .Select(r => Evaluate(r, budget))
            .ToList();
        return new BudgetEvaluation(results);
    }

    public static RuleResult Evaluate(BudgetRule rule, BudgetSnapshot budget)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(budget);
        var parameters = BudgetRuleParameters.ParseValid(rule.RuleType, rule.Parameters);
        var total = budget.Total;

        var (passed, message, details) = rule.RuleType switch
        {
            BudgetRuleType.TotalWithinLimit => TotalWithinLimit(budget, total),
            BudgetRuleType.CategoryShareMax => CategoryShareMax(budget, total, parameters.Category!.Value, parameters.Percent!.Value),
            BudgetRuleType.ItemAmountMax => ItemAmountMax(budget, total, parameters.Percent!.Value),
            BudgetRuleType.ContingencyMin => ContingencyMin(budget, total, parameters.Category!.Value, parameters.Percent!.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule.RuleType, "Unknown rule type."),
        };

        return new RuleResult(rule.Code, rule.Name, rule.RuleType, rule.Severity, passed, message, details);
    }

    private static (bool, string, IReadOnlyDictionary<string, string>) TotalWithinLimit(BudgetSnapshot budget, decimal total)
    {
        var passed = total <= budget.TotalLimit;
        var details = new Dictionary<string, string>
        {
            ["total"] = Money(total),
            ["limit"] = Money(budget.TotalLimit),
        };
        var message = passed
            ? $"The total {Money(total)} is within the limit {Money(budget.TotalLimit)}."
            : $"The total {Money(total)} exceeds the limit {Money(budget.TotalLimit)} by {Money(total - budget.TotalLimit)}.";
        return (passed, message, details);
    }

    private static (bool, string, IReadOnlyDictionary<string, string>) CategoryShareMax(
        BudgetSnapshot budget, decimal total, BudgetCategory category, decimal maxPercent)
    {
        var part = budget.CategoryTotal(category);
        var passed = total == 0 || part * 100m <= maxPercent * total;
        var details = ShareDetails(category, part, total, "maxPercent", maxPercent);
        var message = passed
            ? $"{category} is {Pct(MoneyMath.Percent(part, total))}% of the total (at most {Pct(maxPercent)}%)."
            : $"{category} is {Pct(MoneyMath.Percent(part, total))}% of the total, above the maximum of {Pct(maxPercent)}%.";
        return (passed, message, details);
    }

    private static (bool, string, IReadOnlyDictionary<string, string>) ContingencyMin(
        BudgetSnapshot budget, decimal total, BudgetCategory category, decimal minPercent)
    {
        var part = budget.CategoryTotal(category);
        var passed = total == 0 || part * 100m >= minPercent * total;
        var details = ShareDetails(category, part, total, "minPercent", minPercent);
        var message = passed
            ? $"{category} is {Pct(MoneyMath.Percent(part, total))}% of the total (at least {Pct(minPercent)}%)."
            : $"{category} is {Pct(MoneyMath.Percent(part, total))}% of the total, below the minimum of {Pct(minPercent)}%.";
        return (passed, message, details);
    }

    private static (bool, string, IReadOnlyDictionary<string, string>) ItemAmountMax(BudgetSnapshot budget, decimal total, decimal maxPercent)
    {
        var over = total == 0
            ? []
            : budget.Lines.Where(l => l.Amount * 100m > maxPercent * total)
                .OrderByDescending(l => l.Amount).ThenBy(l => l.Id).ToList();
        var details = new Dictionary<string, string>
        {
            ["total"] = Money(total),
            ["maxPercentOfTotal"] = Pct(maxPercent),
            ["maxItemAmount"] = Money(MoneyMath.Round(maxPercent * total / 100m)),
        };
        if (over.Count > 0)
        {
            details["itemIds"] = string.Join(",", over.Select(l => l.Id));
        }

        var message = over.Count == 0
            ? $"No item is above {Pct(maxPercent)}% of the total."
            : $"{over.Count} item(s) above {Pct(maxPercent)}% of the total: " +
              string.Join(", ", over.Select(l => $"{l.Description} ({Pct(MoneyMath.Percent(l.Amount, total))}%)")) + ".";
        return (over.Count == 0, message, details);
    }

    private static Dictionary<string, string> ShareDetails(BudgetCategory category, decimal part, decimal total, string percentName, decimal percent) =>
        new()
        {
            ["category"] = category.ToString(),
            ["categoryTotal"] = Money(part),
            ["total"] = Money(total),
            ["percent"] = Pct(MoneyMath.Percent(part, total)),
            [percentName] = Pct(percent),
        };

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Pct(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture);
}
