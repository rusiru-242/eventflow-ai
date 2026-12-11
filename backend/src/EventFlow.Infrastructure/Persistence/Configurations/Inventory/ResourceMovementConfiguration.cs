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

internal sealed class ResourceMovementConfiguration : IEntityTypeConfiguration<ResourceMovement>
{
    public void Configure(EntityTypeBuilder<ResourceMovement> b)
    {
        b.ToTable("resource_movements", t =>
        {
            t.HasCheckConstraint("ck_resource_movements_quantity", "quantity > 0");
            t.HasCheckConstraint("ck_resource_movements_unit_quantity", "equipment_unit_id IS NULL OR quantity = 1");
        });
        b.RefersTo<ResourceMovement, ResourceAllocation>(x => x.AllocationId);
        b.RefersTo<ResourceMovement, EquipmentUnit>(x => x.EquipmentUnitId);
        b.RefersToUser(x => x.PerformedBy);
        b.HasIndex(x => x.AllocationId);
        b.HasIndex(x => x.EquipmentUnitId);
        b.HasIndex(x => x.PerformedBy);
    }
}
