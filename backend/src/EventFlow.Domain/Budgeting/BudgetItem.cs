using EventFlow.Domain.Common;

namespace EventFlow.Domain.Budgeting;

/// <summary>Table <c>budget_items</c> (see docs/DATABASE_DESIGN.md).</summary>
public class BudgetItem : AggregateEntity
{
    public Guid BudgetId { get; set; }
    public BudgetCategory Category { get; set; }
    public required string Description { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }
    public BudgetItemSource Source { get; set; } = BudgetItemSource.Manual;
    public Guid? ProposalItemId { get; set; }
}
