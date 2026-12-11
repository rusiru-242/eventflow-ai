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

internal sealed class VenueReservationConfiguration : IEntityTypeConfiguration<VenueReservation>
{
    public void Configure(EntityTypeBuilder<VenueReservation> b)
    {
        // venue_id is indexed by the GiST exclusion constraint ex_venue_reservations_no_overlap (raw-SQL migration).
        b.ToTable("venue_reservations", t =>
        {
            t.HasCheckConstraint("ck_venue_reservations_price", "price >= 0");
            t.HasCheckConstraint("ck_venue_reservations_hold", "status <> 'Held' OR hold_expires_at IS NOT NULL");
            t.HasCheckConstraint("ck_venue_reservations_confirmed",
                "status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)");
        });
        b.Property(x => x.Status).HasDbDefault(BookingStatus.Held);
        b.RefersTo<VenueReservation, Venue>(x => x.VenueId);
        b.RefersTo<VenueReservation, Event>(x => x.EventId);
        b.RefersTo<VenueReservation, AiProposal>(x => x.ProposalId);
        b.RefersToUser(x => x.ConfirmedBy);
        b.HasIndex(x => x.EventId);
        b.HasIndex(x => x.ProposalId);
        b.HasIndex(x => x.ConfirmedBy);
        b.HasIndex(x => x.HoldExpiresAt, "ix_venue_reservations_hold_expiry").HasDatabaseName("ix_venue_reservations_hold_expiry").HasFilter("status = 'Held'");
    }
}
