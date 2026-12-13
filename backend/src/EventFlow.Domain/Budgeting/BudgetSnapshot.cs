namespace EventFlow.Domain.Budgeting;

/// <summary>One active budget line as the rule engine sees it.</summary>
public sealed record BudgetLine(Guid Id, BudgetCategory Category, string Description, decimal Amount);

/// <summary>
/// What the rule engine evaluates: the budget limit and its active lines (removed lines are left out by the caller).
/// <see cref="Total"/> is the sum of the line amounts.
/// </summary>
public sealed record BudgetSnapshot(decimal TotalLimit, IReadOnlyList<BudgetLine> Lines)
{
    public decimal Total => Lines.Sum(l => l.Amount);

    public decimal CategoryTotal(BudgetCategory category) => Lines.Where(l => l.Category == category).Sum(l => l.Amount);

    /// <summary>Totals for every category (0 for categories with no lines), in enum order.</summary>
    public IReadOnlyDictionary<BudgetCategory, decimal> CategoryTotals() =>
        Enum.GetValues<BudgetCategory>().ToDictionary(c => c, CategoryTotal);
}
