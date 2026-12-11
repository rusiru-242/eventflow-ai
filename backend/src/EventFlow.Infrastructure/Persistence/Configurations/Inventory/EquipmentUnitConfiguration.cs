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

internal sealed class EquipmentUnitConfiguration : IEntityTypeConfiguration<EquipmentUnit>
{
    public void Configure(EntityTypeBuilder<EquipmentUnit> b)
    {
        b.ToTable("equipment_units");
        b.Property(x => x.SerialNumber).HasMaxLength(100);
        b.Property(x => x.Status).HasDbDefault(EquipmentUnitStatus.Available);
        b.RefersTo<EquipmentUnit, Equipment>(x => x.EquipmentId);
        b.HasIndex(x => new { x.EquipmentId, x.SerialNumber }).IsUnique().HasDatabaseName("ux_equipment_units_equipment_id_serial_number");
        b.HasIndex(x => new { x.EquipmentId, x.Status });
    }
}
