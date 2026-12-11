using EventFlow.Domain.Access;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Platform;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence.ModelBuilding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventFlow.Infrastructure.Persistence.Configurations.Venues;

internal sealed class VenueFeatureLinkConfiguration : IEntityTypeConfiguration<VenueFeatureLink>
{
    public void Configure(EntityTypeBuilder<VenueFeatureLink> b)
    {
        b.ToTable("venue_feature_links");
        b.HasKey(x => new { x.VenueId, x.FeatureId });
        b.Property(x => x.Notes).HasMaxLength(500);
        b.RefersTo<VenueFeatureLink, Venue>(x => x.VenueId, DeleteBehavior.Cascade);
        b.RefersTo<VenueFeatureLink, VenueFeature>(x => x.FeatureId, DeleteBehavior.Cascade);
        b.HasIndex(x => x.FeatureId);
    }
}
