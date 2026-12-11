using EventFlow.Domain.Common;

namespace EventFlow.Domain.Venues;

/// <summary>Table <c>venue_features</c> (see docs/DATABASE_DESIGN.md).</summary>
public class VenueFeature : AggregateEntity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
}
