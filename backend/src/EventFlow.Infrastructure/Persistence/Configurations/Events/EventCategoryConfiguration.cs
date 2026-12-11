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

internal sealed class EventCategoryConfiguration : IEntityTypeConfiguration<EventCategory>
{
    private const string SlugCheck = SlugFormat.Sql;

    public void Configure(EntityTypeBuilder<EventCategory> b)
    {
        b.ToTable("event_categories", t => t.HasCheckConstraint("ck_event_categories_slug_format", SlugCheck));
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Slug).HasMaxLength(100);
        b.Property(x => x.IsActive).HasDbDefault(true);
        b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_event_categories_name");
        b.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_event_categories_slug");
    }
}
