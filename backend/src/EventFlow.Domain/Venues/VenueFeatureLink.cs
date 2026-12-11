using EventFlow.Domain.Common;

namespace EventFlow.Domain.Venues;

/// <summary>Table <c>venue_feature_links</c> (see docs/DATABASE_DESIGN.md).</summary>
public class VenueFeatureLink : TimestampedEntity
{
    public Guid VenueId { get; set; }
    public Guid FeatureId { get; set; }
    public string? Notes { get; set; }
}
