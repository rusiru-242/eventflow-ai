using EventFlow.Domain.Common;

namespace EventFlow.Domain.Inventory;

/// <summary>Table <c>resource_movements</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ResourceMovement : Entity, IAppendOnly
{
    public Guid AllocationId { get; set; }
    public Guid? EquipmentUnitId { get; set; }
    public MovementType Type { get; set; }
    public int Quantity { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid PerformedBy { get; set; }
    public string? Notes { get; set; }
}
