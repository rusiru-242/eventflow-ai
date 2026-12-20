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

namespace EventFlow.Infrastructure.Persistence.Configurations.Events;

internal sealed class EventConfiguration : IEntityTypeConfiguration<Event>
{
    private const string SlugCheck = SlugFormat.Sql;

    public void Configure(EntityTypeBuilder<Event> b)
    {
        b.ToTable("events", t =>
        {
            t.HasCheckConstraint("ck_events_slug_format", SlugCheck);
            t.HasCheckConstraint("ck_events_expected_attendance", "expected_attendance >= 0");
            t.HasCheckConstraint("ck_events_dates",
                "(starts_at IS NULL AND ends_at IS NULL) OR (starts_at IS NOT NULL AND ends_at IS NOT NULL AND ends_at > starts_at)");
            t.HasCheckConstraint("ck_events_dates_required",
                "status NOT IN ('Approved', 'Scheduled', 'Published', 'Completed') OR starts_at IS NOT NULL");
            t.HasCheckConstraint("ck_events_published", "status <> 'Published' OR published_at IS NOT NULL");
            t.HasCheckConstraint("ck_events_cancelled", "(status = 'Cancelled') = (cancelled_at IS NOT NULL)");
        });
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Slug).HasMaxLength(200);
        b.Property(x => x.Status).HasDbDefault(EventStatus.Draft);
        b.Property(x => x.TimeZone).HasMaxLength(64).HasDbDefault("UTC");
        b.Property(x => x.ExpectedAttendance).HasDbDefault(0);
        b.Property(x => x.Visibility).HasDbDefault(EventVisibility.Private);
        b.RefersToUser(x => x.OrganizerId);
        b.RefersTo<Event, EventCategory>(x => x.CategoryId);
        b.HasIndex(x => x.Slug).IsUnique().HasFilter("deleted_at IS NULL").HasDatabaseName("ux_events_slug");
        b.HasIndex(x => x.OrganizerId);
        b.HasIndex(x => x.CategoryId);
        b.HasIndex(x => x.Status);
        // The staff event list sorts by start date: a page is read in index order, not by sorting every event.
        b.HasIndex(x => new { x.StartsAt, x.Id }, "ix_events_starts_at_id").HasDatabaseName("ix_events_starts_at_id").IsDescending(true, false).HasFilter("deleted_at IS NULL");
        b.HasIndex(x => x.StartsAt, "ix_events_public_listing").HasDatabaseName("ix_events_public_listing").HasFilter("deleted_at IS NULL AND visibility = 'Public' AND status = 'Published'");
    }
}
