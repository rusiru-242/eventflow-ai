using EventFlow.Domain.Common;

namespace EventFlow.Domain.Budgeting;

/// <summary>Table <c>event_budgets</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EventBudget : AggregateEntity
{
    public Guid EventId { get; set; }
    public required string Currency { get; set; }
    public decimal TotalLimit { get; set; }
    public BudgetStatus Status { get; set; } = BudgetStatus.Draft;
    public DateTime? LockedAt { get; set; }
    public Guid? LockedBy { get; set; }
}
