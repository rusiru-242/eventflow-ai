using EventFlow.Domain.Common;

namespace EventFlow.Domain.Inventory;

/// <summary>Table <c>equipment_categories</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EquipmentCategory : AggregateEntity
{
    public required string Name { get; set; }
}
