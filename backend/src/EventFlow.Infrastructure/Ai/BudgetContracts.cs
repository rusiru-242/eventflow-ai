using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Budgeting;

namespace EventFlow.Infrastructure.Ai;

// The budget check of an event: the backend rule engine's results (the only authority), closed candidate fixes with their
// effects recomputed on a copy, and plain-language explanations. The model only explains and orders; it supplies no number.

public static class BudgetFixKinds
{
    public const string Reduce = "reduce_quantity";
    public const string Trim = "trim_to_cap";
    public const string Contingency = "add_contingency";
}

public static class BudgetExplanationSources
{
    public const string Ai = "ai";
    public const string Template = "template";
}

/// <summary>A budget line as the fix generator sees it (quantity and unit cost are needed to propose a new quantity).</summary>
public sealed record BudgetFixLine(
    Guid Id, BudgetCategory Category, string Description, decimal Quantity, decimal UnitCost, decimal Amount, BudgetItemSource Source,
    string? SourceRef);

public sealed record BudgetRuleChange(string RuleCode, bool PassedBefore, bool PassedAfter);

/// <summary>What a fix would do, computed by re-running the rule engine on a copy of the budget. Money is a 2-decimal string.</summary>
public sealed record BudgetFixEffect(
    string TotalBefore, string TotalAfter, string Delta, int FailingBefore, int FailingAfter, IReadOnlyList<BudgetRuleChange> RuleChanges);

/// <summary>
/// One candidate adjustment. <c>itemId</c> is the line it changes (null for a new line), <c>newQuantity</c> and
/// <c>unitCost</c> are what the line would become: the backend's numbers, never the model's.
/// </summary>
public sealed record BudgetFix(
    string Id, string Kind, string Title, Guid? ItemId, BudgetCategory Category, string Description, string NewQuantity, string UnitCost,
    string NewAmount, BudgetFixEffect Effect);

/// <summary>A fix as shown: the model's reason and trade-off when it recommended it (null for a rule-based order).</summary>
public sealed record BudgetFixView(
    BudgetFix Fix, int Rank, bool Recommended, string? Reason, string? TradeOff, string RecommendedBy);

public sealed record BudgetRuleView(
    string RuleCode, string RuleName, BudgetRuleType RuleType, RuleSeverity Severity, bool Passed, string Message,
    IReadOnlyDictionary<string, string> Details, string Explanation, string ExplanationSource);

/// <summary>Whether an approval policy matches the budget as it stands, and what it would ask of the reviewers.</summary>
public sealed record BudgetApprovalOutlook(bool PolicyFound, string? PolicyName, int MinApprovals, string? RequiredRole, string Note);

/// <summary>Backend-computed amounts around the budget: what holds and the accepted plan already imply.</summary>
public sealed record BudgetContext(string? PlanTotal, string? VenueHolds, string? EquipmentHolds, int LineCount);

public sealed record BudgetCheckResponse(
    Guid EventId, string Provenance, string Currency, string Total, string Limit, bool HasBlockingFailures, int WarningCount,
    IReadOnlyList<BudgetRuleView> Rules, IReadOnlyList<BudgetFixView> Fixes, IReadOnlyList<string> Risks, string? Note,
    BudgetApprovalOutlook Approval, BudgetContext Context, AiAssistState Ai, bool Stale, string Fingerprint, DateTime ComputedAt,
    string Authority);

public sealed record BudgetRunResult(Guid RunId, int Fixes, int FailingRules);

/// <summary>POST /events/{id}/budget-check/fixes: the fix to apply and the fingerprint of the check the organizer saw.</summary>
public sealed record BudgetFixApplyRequest(string FixId, string? Fingerprint = null);

public sealed record BudgetFixApplyResponse(Guid EventId, string FixId, string Kind, Guid? ItemId, string Outcome, BudgetCheckResponse Check);

// ---- What the model sends back (POST /ai/proposals, budgetAdvice) -----------------------------------------------

/// <summary><c>estimatedSaving</c> exists only so that a model-supplied number is seen and refused; it is never used.</summary>
public sealed record BudgetExplanationInput(string RuleCode, string Text);

public sealed record BudgetRecommendationInput(string FixId, string Reason, string? TradeOff = null, string? EstimatedSaving = null);

public sealed record BudgetAdviceInput(
    IReadOnlyList<BudgetExplanationInput> Explanations, IReadOnlyList<BudgetRecommendationInput> Recommendations,
    IReadOnlyList<string>? Risks = null, string? Note = null);

/// <summary>The stored, validated advice (text only; every figure is read from the live budget when it is shown).</summary>
public sealed record BudgetAdviceSection(
    IReadOnlyList<BudgetExplanationInput> Explanations, IReadOnlyList<BudgetRecommendationInput> Recommendations,
    IReadOnlyList<string> Risks, string? Note, string Fingerprint);

// ---- What the backend gives the AI service for a budget run (inside POST /v1/runs) -------------------------------

public sealed record AiBudgetEvent(string Title, string? Description, int ExpectedAttendance, string Currency);

public sealed record AiBudgetLine(Guid Id, string Category, string Description, string Quantity, string UnitCost, string Amount);

public sealed record AiBudgetRule(
    string Code, string Name, string RuleType, string Severity, bool Passed, string Message, IReadOnlyDictionary<string, string> Details);

public sealed record AiBudgetFix(
    string Id, string Kind, string Title, string Category, string NewQuantity, string NewAmount, BudgetFixEffect Effect);

public sealed record AiBudgetRunInput(
    AiBudgetEvent Event, string Total, string Limit, IReadOnlyList<AiBudgetLine> Lines, IReadOnlyList<AiBudgetRule> Rules,
    IReadOnlyList<AiBudgetFix> Fixes, BudgetContext Context, BudgetApprovalOutlook Approval);

/// <summary>What a budget run was started with, stored in its step: the run's closed fix and rule sets and the fingerprint.</summary>
public sealed record BudgetRunFacts(AiBudgetRunInput Input, string Fingerprint);
