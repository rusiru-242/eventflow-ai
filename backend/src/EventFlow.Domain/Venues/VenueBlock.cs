using EventFlow.Domain.Common;

namespace EventFlow.Domain.Venues;

/// <summary>Table <c>venue_blocks</c> (see docs/DATABASE_DESIGN.md).</summary>
public class VenueBlock : AggregateEntity
{
    public Guid VenueId { get; set; }
    public required TimeWindow During { get; set; }
    public required string Reason { get; set; }
}
