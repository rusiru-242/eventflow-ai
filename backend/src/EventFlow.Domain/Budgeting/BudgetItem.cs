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

    /// <summary>
    /// Where a suggested line came from (<c>reservation:&lt;id&gt;</c>, <c>allocation:&lt;id&gt;</c>), so accepting the
    /// suggestion again updates this line. Null for lines typed in by hand.
    /// </summary>
    public string? SourceRef { get; set; }

    /// <summary>
    /// Set when the line is removed from a Draft budget. Budget items are never deleted (the app role has no DELETE
    /// on the table, decision Q4): a removed line stays for the record but no longer counts.
    /// </summary>
    public DateTime? RemovedAt { get; set; }

    public Guid? RemovedBy { get; set; }
}
