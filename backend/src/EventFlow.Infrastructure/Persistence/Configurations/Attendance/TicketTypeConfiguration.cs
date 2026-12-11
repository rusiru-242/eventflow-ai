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

internal sealed class TicketTypeConfiguration : IEntityTypeConfiguration<TicketType>
{
    public void Configure(EntityTypeBuilder<TicketType> b)
    {
        b.ToTable("ticket_types", t =>
        {
            t.HasCheckConstraint("ck_ticket_types_price", "price >= 0");
            t.HasCheckConstraint("ck_ticket_types_capacity", "capacity > 0");
            t.HasCheckConstraint("ck_ticket_types_sold", "sold >= 0");
            t.HasCheckConstraint("ck_ticket_types_sold_le_capacity", "sold <= capacity");
            t.HasCheckConstraint("ck_ticket_types_sales_window",
                "sales_starts_at IS NULL OR sales_ends_at IS NULL OR sales_ends_at > sales_starts_at");
        });
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Price).HasDbDefault(0m);
        b.Property(x => x.Sold).HasDbDefault(0);
        b.RefersTo<TicketType, Event>(x => x.EventId);
        b.HasIndex(x => new { x.EventId, x.Name }).IsUnique().HasDatabaseName("ux_ticket_types_event_id_name");
    }
}
