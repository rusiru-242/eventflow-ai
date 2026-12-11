using EventFlow.Domain.Common;

namespace EventFlow.Domain.Budgeting;

/// <summary>Table <c>budget_rules</c> (see docs/DATABASE_DESIGN.md).</summary>
public class BudgetRule : AggregateEntity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public BudgetRuleType RuleType { get; set; }
    public string Parameters { get; set; } = "{}";
    public RuleSeverity Severity { get; set; }
    public bool IsActive { get; set; } = true;
}
