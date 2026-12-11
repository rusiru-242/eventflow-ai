using EventFlow.Domain.Common;

namespace EventFlow.Domain.Budgeting;

/// <summary>Table <c>expenses</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Expense : AggregateEntity
{
    public Guid BudgetId { get; set; }
    public Guid? BudgetItemId { get; set; }
    public decimal Amount { get; set; }
    public DateTime IncurredAt { get; set; }
    public required string Description { get; set; }
    public Guid RecordedBy { get; set; }
    public Guid? ReceiptAttachmentId { get; set; }
}
