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

namespace EventFlow.Infrastructure.Persistence.Configurations.Inventory;

internal sealed class ResourceAllocationConfiguration : IEntityTypeConfiguration<ResourceAllocation>
{
    public void Configure(EntityTypeBuilder<ResourceAllocation> b)
    {
        // equipment_id is indexed by the GiST index ix_resource_allocations_equipment_id_during (raw-SQL migration).
        b.ToTable("resource_allocations", t =>
        {
            t.HasCheckConstraint("ck_resource_allocations_quantity", "quantity > 0");
            t.HasCheckConstraint("ck_resource_allocations_hold", "status <> 'Held' OR hold_expires_at IS NOT NULL");
            t.HasCheckConstraint("ck_resource_allocations_confirmed",
                "status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)");
        });
        b.Property(x => x.Status).HasDbDefault(BookingStatus.Held);
        b.RefersTo<ResourceAllocation, Equipment>(x => x.EquipmentId);
        b.RefersTo<ResourceAllocation, Event>(x => x.EventId);
        b.RefersTo<ResourceAllocation, AiProposal>(x => x.ProposalId);
        b.RefersToUser(x => x.ConfirmedBy);
        b.HasIndex(x => x.EventId);
        b.HasIndex(x => x.ProposalId);
        b.HasIndex(x => x.ConfirmedBy);
        b.HasIndex(x => x.HoldExpiresAt, "ix_resource_allocations_hold_expiry").HasDatabaseName("ix_resource_allocations_hold_expiry").HasFilter("status = 'Held'");
    }
}
