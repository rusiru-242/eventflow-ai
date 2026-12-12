using System.Text.Json;
using EventFlow.Domain.Budgeting;

namespace EventFlow.Infrastructure.Budgeting;

public static class BudgetAuditActions
{
    public const string BudgetCreated = "budget.created";
    public const string LimitChanged = "budget.limit_changed";
    public const string ItemAdded = "budget.item_added";
    public const string ItemChanged = "budget.item_changed";
    public const string ItemRemoved = "budget.item_removed";
    public const string SuggestionsAccepted = "budget.suggestions_accepted";
    public const string ExpenseRecorded = "budget.expense_recorded";
    public const string BudgetLocked = "budget.locked";
    public const string RuleCreated = "budget_rule.created";
    public const string RuleChanged = "budget_rule.changed";

    public const string BudgetEntity = "EventBudget";
    public const string ItemEntity = "BudgetItem";
    public const string ExpenseEntity = "Expense";
    public const string RuleEntity = "BudgetRule";
}

// ---- Commands -----------------------------------------------------------------------------------------------

public sealed record BudgetItemCommand(BudgetCategory Category, string Description, decimal Quantity, decimal UnitCost);

public sealed record ExpenseCommand(decimal Amount, DateTime IncurredAt, string Description, Guid? BudgetItemId);

public sealed record BudgetRuleCommand(string Name, BudgetRuleType RuleType, JsonElement Parameters, RuleSeverity Severity, bool IsActive);

// ---- Responses ----------------------------------------------------------------------------------------------

/// <summary>A budget line. Money is a 2-decimal string in the budget's currency; <see cref="Amount"/> = round(quantity × unitCost, 2).</summary>
public sealed record BudgetItemResponse(
    Guid Id, BudgetCategory Category, string Description, decimal Quantity, string UnitCost, string Amount, BudgetItemSource Source,
    string? SourceRef, DateTime CreatedAt, DateTime UpdatedAt, string Version);

/// <summary>Planned (active lines), actual (expenses linked to lines of the category) and variance = planned − actual.</summary>
public sealed record CategoryTotal(BudgetCategory Category, string Planned, string Actual, string Variance);

public sealed record ExpenseResponse(
    Guid Id, Guid? BudgetItemId, BudgetCategory? Category, string Amount, string Currency, DateTime IncurredAt, string Description,
    Guid RecordedBy, DateTime CreatedAt);

public sealed record RuleResultResponse(
    string RuleCode, string RuleName, BudgetRuleType RuleType, RuleSeverity Severity, bool Passed, string Message,
    IReadOnlyDictionary<string, string> Details);

/// <summary>The active rules run now against the budget's active lines.</summary>
public sealed record BudgetEvaluationResponse(
    string Total, string Limit, string Currency, bool HasBlockingFailures, int WarningCount, IReadOnlyList<RuleResultResponse> Results,
    DateTime EvaluatedAt);

/// <summary>
/// An event budget. <see cref="Planned"/> is the sum of the active lines, <see cref="Actual"/> of all expenses,
/// <see cref="Variance"/> = planned − actual and <see cref="Remaining"/> = limit − planned. Expenses not linked to a line
/// count in <see cref="UnassignedActual"/> only. <see cref="RecentExpenses"/> holds the latest 20; page through all of
/// them with <c>GET /events/{id}/expenses</c>.
/// </summary>
public sealed record BudgetResponse(
    Guid Id, Guid EventId, string Currency, string TotalLimit, BudgetStatus Status, DateTime? LockedAt, Guid? LockedBy,
    string Planned, string Actual, string Variance, string Remaining, string UnassignedActual,
    IReadOnlyList<BudgetItemResponse> Items, IReadOnlyList<CategoryTotal> Categories, int ExpenseCount,
    IReadOnlyList<ExpenseResponse> RecentExpenses, BudgetEvaluationResponse Evaluation, DateTime CreatedAt, DateTime UpdatedAt,
    string Version);

/// <summary>
/// A budget line suggested from a venue reservation (<c>reservation:&lt;id&gt;</c>, its price) or an allocation
/// (<c>allocation:&lt;id&gt;</c>, the item's current daily rate × quantity × days). <see cref="ExistingItemId"/> is the
/// line created when it was last accepted; <see cref="UpToDate"/> is true when that line already has these figures.
/// </summary>
public sealed record BudgetSuggestion(
    string Key, BudgetCategory Category, string Description, decimal Quantity, string UnitCost, string Amount,
    Guid? ExistingItemId, string? ExistingAmount, bool UpToDate);

public sealed record BudgetSuggestionsResponse(string Currency, IReadOnlyList<BudgetSuggestion> Items);

public sealed record BudgetRuleResponse(
    Guid Id, string Code, string Name, BudgetRuleType RuleType, JsonElement Parameters, RuleSeverity Severity, bool IsActive,
    DateTime CreatedAt, DateTime UpdatedAt, string Version);
