using System.Text.Json;
using System.Text.RegularExpressions;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

/// <summary>The budget's limit, a 2-decimal string in the platform currency (LKR).</summary>
public sealed record BudgetInput(string TotalLimit)
{
    internal decimal Limit => Money.TryParse(TotalLimit, out var value) ? value : 0m;
}

/// <summary>A budget line. The amount is computed by the server: round(quantity × unitCost, 2), half away from zero.</summary>
public sealed record BudgetItemInput(BudgetCategory Category, string Description, decimal Quantity, string UnitCost)
{
    internal BudgetItemCommand ToCommand()
    {
        Money.TryParse(UnitCost, out var unitCost); // validated
        return new BudgetItemCommand(Category, Description, Quantity, unitCost);
    }
}

/// <summary>The suggestion keys to accept (<c>reservation:&lt;id&gt;</c>, <c>allocation:&lt;id&gt;</c>).</summary>
public sealed record AcceptSuggestionsRequest(IReadOnlyList<string> Keys);

/// <summary>An expense (an actual cost). <see cref="BudgetItemId"/> links it to a line of the budget.</summary>
public sealed record ExpenseInput(string Amount, DateTime IncurredAt, string Description, Guid? BudgetItemId)
{
    internal ExpenseCommand ToCommand()
    {
        Money.TryParse(Amount, out var amount); // validated
        return new ExpenseCommand(amount, IncurredAt, Description, BudgetItemId);
    }
}

/// <summary>A new budget rule. <see cref="Parameters"/> depends on the rule type (see docs/API_DOCUMENTATION.md).</summary>
public sealed record BudgetRuleCreateInput(string Code, string Name, BudgetRuleType RuleType, JsonElement Parameters, RuleSeverity Severity, bool? IsActive)
{
    internal BudgetRuleCommand ToCommand() => new(Name, RuleType, Parameters, Severity, IsActive ?? true);
}

/// <summary>A budget rule's settings (the code cannot change). Set <see cref="IsActive"/> to false to retire it.</summary>
public sealed record BudgetRuleUpdateInput(string Name, BudgetRuleType RuleType, JsonElement Parameters, RuleSeverity Severity, bool IsActive)
{
    internal BudgetRuleCommand ToCommand() => new(Name, RuleType, Parameters, Severity, IsActive);
}

/// <summary>
/// An approval policy. <see cref="Condition"/> is <c>{}</c> or <c>{"all"|"any": [{field, op, value}]}</c>;
/// <see cref="RequiredRole"/> is a role name such as <c>EventApprover</c>.
/// </summary>
public sealed record ApprovalPolicyInput(
    string Name, ApprovalAppliesTo AppliesTo, JsonElement Condition, string RequiredRole, int MinApprovals, int? SortOrder, bool? IsActive)
{
    internal ApprovalPolicyCommand ToCommand() => new(Name, AppliesTo, Condition, RequiredRole, MinApprovals, SortOrder ?? 100, IsActive ?? true);
}

/// <summary>A decision. Reject and RequestChanges need a comment; <see cref="Override"/> needs approvals.override and a comment.</summary>
public sealed record DecisionInput(ApprovalDecisionType Decision, string? Comment, bool? Override)
{
    internal DecisionCommand ToCommand() => new(Decision, Comment, Override ?? false);
}

internal static partial class BudgetContractRules
{
    public const int MaxKeys = 100;
    public const int MaxKey = 100;
    public const int MaxComment = 2000;
    public const int MaxRoleName = 256;
    public const int MaxSortOrder = 100_000;

    [GeneratedRegex("^[A-Z0-9_]+$")]
    public static partial Regex Code();

    public const string MoneyMessage = "Use a non-negative amount with up to 2 decimals, as a string, for example \"1500.00\".";
}

internal sealed class BudgetInputValidator : AbstractValidator<BudgetInput>
{
    public BudgetInputValidator() =>
        RuleFor(x => x.TotalLimit).NotEmpty().Must(v => Money.TryParse(v, out _)).WithMessage(BudgetContractRules.MoneyMessage);
}

internal sealed class BudgetItemInputValidator : AbstractValidator<BudgetItemInput>
{
    public BudgetItemInputValidator()
    {
        RuleFor(x => x.Category).IsInEnum();
        RuleFor(x => x.Description).NotEmpty().MaximumLength(BudgetRulesLimits.MaxDescription);
        RuleFor(x => x.Quantity).GreaterThan(0).LessThanOrEqualTo(MoneyMath.MaxQuantity)
            .Must(MoneyMath.HasAtMostTwoDecimals).WithMessage("quantity must be greater than 0 with at most 2 decimals.");
        RuleFor(x => x.UnitCost).NotEmpty().Must(v => Money.TryParse(v, out _)).WithMessage(BudgetContractRules.MoneyMessage);
    }
}

internal sealed class AcceptSuggestionsRequestValidator : AbstractValidator<AcceptSuggestionsRequest>
{
    public AcceptSuggestionsRequestValidator()
    {
        RuleFor(x => x.Keys).NotEmpty().Must(k => k is null || k.Count <= BudgetContractRules.MaxKeys)
            .WithMessage($"Accept at most {BudgetContractRules.MaxKeys} suggestions at once.");
        RuleForEach(x => x.Keys).NotEmpty().MaximumLength(BudgetContractRules.MaxKey);
    }
}

internal sealed class ExpenseInputValidator : AbstractValidator<ExpenseInput>
{
    public ExpenseInputValidator()
    {
        RuleFor(x => x.Amount).NotEmpty()
            .Must(v => Money.TryParse(v, out var amount) && amount > 0).WithMessage("Use an amount greater than 0 with up to 2 decimals, as a string.");
        RuleFor(x => x.IncurredAt).NotEqual(default(DateTime)).WithMessage("incurredAt is required (UTC).");
        RuleFor(x => x.Description).NotEmpty().MaximumLength(BudgetRulesLimits.MaxDescription);
    }
}

internal sealed class BudgetRuleCreateInputValidator : AbstractValidator<BudgetRuleCreateInput>
{
    public BudgetRuleCreateInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(BudgetRulesLimits.MaxRuleCode)
            .Must(c => c is null || BudgetContractRules.Code().IsMatch(c)).WithMessage("Use upper-case letters, digits and '_'.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(BudgetRulesLimits.MaxRuleName);
        RuleFor(x => x.RuleType).IsInEnum();
        RuleFor(x => x.Severity).IsInEnum();
    }
}

internal sealed class BudgetRuleUpdateInputValidator : AbstractValidator<BudgetRuleUpdateInput>
{
    public BudgetRuleUpdateInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(BudgetRulesLimits.MaxRuleName);
        RuleFor(x => x.RuleType).IsInEnum();
        RuleFor(x => x.Severity).IsInEnum();
    }
}

internal sealed class ApprovalPolicyInputValidator : AbstractValidator<ApprovalPolicyInput>
{
    public ApprovalPolicyInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(BudgetRulesLimits.MaxRuleName);
        RuleFor(x => x.AppliesTo).IsInEnum();
        RuleFor(x => x.RequiredRole).NotEmpty().MaximumLength(BudgetContractRules.MaxRoleName);
        RuleFor(x => x.MinApprovals).InclusiveBetween(1, ApprovalPolicyService.MaxMinApprovals);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, BudgetContractRules.MaxSortOrder).When(x => x.SortOrder is not null);
    }
}

internal sealed class DecisionInputValidator : AbstractValidator<DecisionInput>
{
    public DecisionInputValidator()
    {
        RuleFor(x => x.Decision).IsInEnum();
        RuleFor(x => x.Comment).MaximumLength(BudgetContractRules.MaxComment);
    }
}
