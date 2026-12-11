using EventFlow.Domain.Common;

namespace EventFlow.Domain.Inventory;

/// <summary>Table <c>equipment_units</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EquipmentUnit : AggregateEntity
{
    public Guid EquipmentId { get; set; }
    public required string SerialNumber { get; set; }
    public EquipmentUnitStatus Status { get; set; } = EquipmentUnitStatus.Available;
}
