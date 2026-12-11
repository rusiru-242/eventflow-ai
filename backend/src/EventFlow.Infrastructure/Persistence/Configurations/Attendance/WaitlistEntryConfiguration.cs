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

namespace EventFlow.Infrastructure.Persistence.Configurations.Attendance;

internal sealed class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> b)
    {
        b.ToTable("waitlist", t => t.HasCheckConstraint("ck_waitlist_position", "position > 0"));
        b.RefersTo<WaitlistEntry, Event>(x => x.EventId);
        b.RefersToUser(x => x.UserId);
        b.RefersTo<WaitlistEntry, TicketType>(x => x.TicketTypeId);
        b.HasIndex(x => new { x.EventId, x.UserId }, "ux_waitlist_active").HasDatabaseName("ux_waitlist_active").IsUnique().HasFilter("promoted_at IS NULL");
        b.HasIndex(x => new { x.TicketTypeId, x.Position }, "ux_waitlist_ticket_type_id_position").HasDatabaseName("ux_waitlist_ticket_type_id_position").IsUnique();
        b.HasIndex(x => new { x.TicketTypeId, x.Position }, "ix_waitlist_next").HasDatabaseName("ix_waitlist_next").HasFilter("promoted_at IS NULL");
        b.HasIndex(x => x.EventId);
        b.HasIndex(x => x.UserId);
    }
}
