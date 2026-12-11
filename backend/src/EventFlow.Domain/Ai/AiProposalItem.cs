using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_proposal_items</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiProposalItem : Entity, IAppendOnly
{
    public Guid ProposalId { get; set; }
    public ProposalItemType ItemType { get; set; }
    public Guid? VenueId { get; set; }
    public Guid? EquipmentId { get; set; }
    public int? Quantity { get; set; }
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public decimal? Amount { get; set; }
    public BudgetCategory? CostCategory { get; set; }
    public int Rank { get; set; } = 1;
    public string? Notes { get; set; }
}
