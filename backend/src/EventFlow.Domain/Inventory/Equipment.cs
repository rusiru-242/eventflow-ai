using EventFlow.Domain.Common;

namespace EventFlow.Domain.Inventory;

/// <summary>Table <c>equipment</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Equipment : AggregateEntity, ISoftDeletable
{
    public Guid CategoryId { get; set; }
    public required string Name { get; set; }
    public required string Sku { get; set; }
    public string? Description { get; set; }
    public string UnitOfMeasure { get; set; } = "unit";
    public int TotalQuantity { get; set; }
    public decimal DailyRate { get; set; }
    public required string Currency { get; set; }
    public bool IsSerialized { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? DeletedAt { get; set; }
}
