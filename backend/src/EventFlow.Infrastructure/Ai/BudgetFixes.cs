using System.Globalization;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// Candidate fixes for a budget that fails rules (pure and deterministic; the model never sees a formula, only the
/// closed list this produces). Each candidate changes a copy of the lines and re-runs the Phase 08 rule engine on it, so
/// its effect is the engine's own verdict. Only lines typed in or taken from an accepted plan are adjusted: a line that
/// mirrors a reservation or allocation (it has a source reference) follows that booking and is changed there.
/// <list type="bullet">
/// <item><b>reduce_quantity</b>: the line's quantity falls by <c>ReducePercent</c> % (rounded up, at least 1).</item>
/// <item><b>trim_to_cap</b>: for a line above the item cap, the quantity at which it fits the cap, but never below the reduce step.</item>
/// <item><b>add_contingency</b>: for a contingency minimum, a new line sized to reach the minimum share.</item>
/// </list>
/// A candidate is kept when it makes a failing rule pass or lowers the total of a budget over its limit. Order: fewest
/// failing rules left, fewest newly broken, lowest new total, then id.
/// </summary>
public static class BudgetFixes
{
    public const int DefaultReducePercent = 25;
    public const int DefaultMaxFixes = 12;
    public const string ContingencyDescription = "Contingency reserve";

    public static IReadOnlyList<BudgetFix> Generate(
        IReadOnlyList<BudgetRule> rules, decimal limit, IReadOnlyList<BudgetFixLine> lines, int reducePercent = DefaultReducePercent,
        int maxFixes = DefaultMaxFixes)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(lines);
        var before = Evaluate(rules, limit, lines);
        var failing = before.Results.Where(r => !r.Passed).ToList();
        if (failing.Count == 0)
        {
            return [];
        }

        var total = lines.Sum(l => l.Amount);
        var overLimit = failing.Any(r => r.RuleType == BudgetRuleType.TotalWithinLimit);
        var candidates = new List<(string Id, string Kind, string Title, Guid? ItemId, BudgetCategory Category, string Description,
            decimal Quantity, decimal Unit, IReadOnlyList<BudgetFixLine> After)>();

        foreach (var line in lines.Where(l => l.SourceRef is null && l.Quantity > 0 && l.UnitCost > 0).OrderBy(l => l.Id))
        {
            var reduced = Math.Max(1m, Math.Ceiling(line.Quantity * (100 - reducePercent) / 100m));
            if (reduced < line.Quantity)
            {
                candidates.Add(($"{BudgetFixKinds.Reduce}:{line.Id:N}", BudgetFixKinds.Reduce,
                    $"Reduce “{line.Description}” from {Q(line.Quantity)} to {Q(reduced)}", line.Id, line.Category, line.Description, reduced, line.UnitCost,
                    Replace(lines, line, reduced)));
            }

            foreach (var rule in failing.Where(r => r.RuleType == BudgetRuleType.ItemAmountMax))
            {
                if (!Percent(rules, rule.RuleCode, out var maxPercent))
                {
                    continue;
                }

                var cap = MoneyMath.Round(maxPercent * total / 100m);
                if (line.Amount <= cap)
                {
                    continue;
                }

                var fit = Math.Floor(cap / line.UnitCost);
                var target = Math.Max(reduced, Math.Max(1m, fit));
                if (target < line.Quantity && target != reduced)
                {
                    candidates.Add(($"{BudgetFixKinds.Trim}:{line.Id:N}", BudgetFixKinds.Trim,
                        $"Trim “{line.Description}” to {Q(target)} to fit the item cap", line.Id, line.Category, line.Description, target, line.UnitCost,
                        Replace(lines, line, target)));
                }
            }
        }

        foreach (var rule in failing.Where(r => r.RuleType == BudgetRuleType.ContingencyMin))
        {
            var rawRule = rules.First(r => r.Code == rule.RuleCode);
            var parameters = BudgetRuleParameters.ParseValid(rawRule.RuleType, rawRule.Parameters);
            if (parameters.Category is not { } category || parameters.Percent is not { } minPercent || minPercent >= 100m)
            {
                continue;
            }

            var part = lines.Where(l => l.Category == category).Sum(l => l.Amount);
            var needed = Math.Ceiling((minPercent * total - 100m * part) / (100m - minPercent) * 100m) / 100m;
            if (needed <= 0 || needed > MoneyMath.MaxAmount || candidates.Any(c => c.Id == $"{BudgetFixKinds.Contingency}:{category}"))
            {
                continue;
            }

            var added = new BudgetFixLine(Guid.Empty, category, ContingencyDescription, 1m, needed, needed, BudgetItemSource.Manual, null);
            candidates.Add(($"{BudgetFixKinds.Contingency}:{category}", BudgetFixKinds.Contingency,
                $"Add a {category} contingency line", null, category, ContingencyDescription, 1m, needed, [.. lines, added]));
        }

        var beforePassed = before.Results.ToDictionary(r => r.RuleCode, r => r.Passed);
        var kept = new List<(BudgetFix Fix, int Failing, int Broken, decimal Total)>();
        foreach (var c in candidates)
        {
            var after = Evaluate(rules, limit, c.After);
            var changes = after.Results.Select(r => new BudgetRuleChange(r.RuleCode, beforePassed.GetValueOrDefault(r.RuleCode, true), r.Passed)).ToList();
            var fixedNow = changes.Count(x => !x.PassedBefore && x.PassedAfter);
            var newTotal = c.After.Sum(l => l.Amount);
            if (fixedNow == 0 && !(overLimit && newTotal < total))
            {
                continue;
            }

            var failingAfter = after.Results.Count(r => !r.Passed);
            var effect = new BudgetFixEffect(Money.Format(total), Money.Format(newTotal), Money.Format(newTotal - total), failing.Count, failingAfter,
                [.. changes.Where(x => x.PassedBefore != x.PassedAfter)]);
            var fix = new BudgetFix(c.Id, c.Kind, c.Title, c.ItemId, c.Category, c.Description, Q(c.Quantity), Money.Format(c.Unit),
                Money.Format(MoneyMath.LineAmount(c.Quantity, c.Unit)), effect);
            kept.Add((fix, failingAfter, changes.Count(x => x.PassedBefore && !x.PassedAfter), newTotal));
        }

        return [.. kept.OrderBy(k => k.Failing).ThenBy(k => k.Broken).ThenBy(k => k.Total).ThenBy(k => k.Fix.Id, StringComparer.Ordinal)
            .Take(Math.Max(0, maxFixes)).Select(k => k.Fix)];
    }

    public static BudgetEvaluation Evaluate(IReadOnlyList<BudgetRule> rules, decimal limit, IReadOnlyList<BudgetFixLine> lines) =>
        BudgetRuleEngine.Evaluate(rules, new BudgetSnapshot(limit, [.. lines.Select(l => new BudgetLine(l.Id, l.Category, l.Description, l.Amount))]));

    private static IReadOnlyList<BudgetFixLine> Replace(IReadOnlyList<BudgetFixLine> lines, BudgetFixLine line, decimal quantity) =>
        [.. lines.Select(l => l.Id == line.Id ? l with { Quantity = quantity, Amount = MoneyMath.LineAmount(quantity, l.UnitCost) } : l)];

    private static bool Percent(IReadOnlyList<BudgetRule> rules, string code, out decimal percent)
    {
        var rule = rules.First(r => r.Code == code);
        var parsed = BudgetRuleParameters.ParseValid(rule.RuleType, rule.Parameters);
        percent = parsed.Percent ?? 0m;
        return parsed.Percent is not null;
    }

    private static string Q(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
