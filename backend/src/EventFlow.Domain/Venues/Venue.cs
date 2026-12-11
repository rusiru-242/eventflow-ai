using EventFlow.Domain.Common;

namespace EventFlow.Domain.Venues;

/// <summary>Table <c>venues</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Venue : AggregateEntity, ISoftDeletable
{
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public string? Description { get; set; }
    public required string AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public required string City { get; set; }
    public string? Region { get; set; }
    public string? PostalCode { get; set; }
    public required string Country { get; set; }
    public int Capacity { get; set; }
    public decimal HourlyRate { get; set; }
    public decimal? DailyRate { get; set; }
    public required string Currency { get; set; }
    public required string TimeZone { get; set; }
    public Guid? ManagerId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? DeletedAt { get; set; }
}
