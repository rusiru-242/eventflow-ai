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

internal sealed class VenueFeatureConfiguration : IEntityTypeConfiguration<VenueFeature>
{
    public void Configure(EntityTypeBuilder<VenueFeature> b)
    {
        b.ToTable("venue_features", t => t.HasCheckConstraint("ck_venue_features_code_format", "code ~ '^[A-Z0-9_]+$'"));
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_venue_features_code");
    }
}
