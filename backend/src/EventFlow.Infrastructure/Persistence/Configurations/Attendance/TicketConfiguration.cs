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

internal sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> b)
    {
        b.ToTable("tickets");
        b.Property(x => x.Code).HasMaxLength(32);
        b.Property(x => x.Status).HasDbDefault(TicketStatus.Valid);
        b.RefersTo<Ticket, EventRegistration>(x => x.RegistrationId);
        b.HasIndex(x => x.RegistrationId).IsUnique().HasDatabaseName("ux_tickets_registration_id");
        b.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_tickets_code");
    }
}
