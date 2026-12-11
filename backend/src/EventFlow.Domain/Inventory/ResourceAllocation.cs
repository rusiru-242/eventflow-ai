using EventFlow.Domain.Common;

namespace EventFlow.Domain.Inventory;

/// <summary>Table <c>resource_allocations</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ResourceAllocation : AggregateEntity
{
    public Guid EquipmentId { get; set; }
    public Guid EventId { get; set; }
    public int Quantity { get; set; }
    public required TimeWindow During { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.Held;
    public DateTime? HoldExpiresAt { get; set; }
    public Guid? ProposalId { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
}
