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

internal sealed class EventRegistrationConfiguration : IEntityTypeConfiguration<EventRegistration>
{
    public void Configure(EntityTypeBuilder<EventRegistration> b)
    {
        b.ToTable("event_registrations", t =>
            t.HasCheckConstraint("ck_event_registrations_cancelled", "(status = 'Cancelled') = (cancelled_at IS NOT NULL)"));
        b.Property(x => x.Status).HasDbDefault(RegistrationStatus.Registered);
        b.RefersTo<EventRegistration, Event>(x => x.EventId);
        b.RefersToUser(x => x.UserId);
        b.RefersTo<EventRegistration, TicketType>(x => x.TicketTypeId);
        b.HasIndex(x => new { x.EventId, x.UserId }, "ux_event_registrations_active").HasDatabaseName("ux_event_registrations_active").IsUnique().HasFilter("status = 'Registered'");
        b.HasIndex(x => new { x.EventId, x.Status });
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.TicketTypeId);
    }
}
