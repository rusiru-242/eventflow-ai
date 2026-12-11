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

internal sealed class VenueConfiguration : IEntityTypeConfiguration<Venue>
{
    private const string SlugCheck = SlugFormat.Sql;

    public void Configure(EntityTypeBuilder<Venue> b)
    {
        b.ToTable("venues", t =>
        {
            t.HasCheckConstraint("ck_venues_slug_format", SlugCheck);
            t.HasCheckConstraint("ck_venues_country_format", "country ~ '^[A-Z]{2}$'");
            t.HasCheckConstraint("ck_venues_capacity", "capacity > 0");
            t.HasCheckConstraint("ck_venues_hourly_rate", "hourly_rate >= 0");
            t.HasCheckConstraint("ck_venues_daily_rate", "daily_rate IS NULL OR daily_rate >= 0");
        });
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Slug).HasMaxLength(200);
        b.Property(x => x.AddressLine1).HasMaxLength(200);
        b.Property(x => x.AddressLine2).HasMaxLength(200);
        b.Property(x => x.City).HasMaxLength(100);
        b.Property(x => x.Region).HasMaxLength(100);
        b.Property(x => x.PostalCode).HasMaxLength(20);
        b.Property(x => x.Country).HasColumnType("char(2)");
        b.Property(x => x.TimeZone).HasMaxLength(64);
        b.Property(x => x.IsActive).HasDbDefault(true);
        b.RefersToUser(x => x.ManagerId);
        b.HasIndex(x => x.Slug).IsUnique().HasFilter("deleted_at IS NULL").HasDatabaseName("ux_venues_slug");
        b.HasIndex(x => x.ManagerId);
        b.HasIndex(x => x.City);
    }
}
