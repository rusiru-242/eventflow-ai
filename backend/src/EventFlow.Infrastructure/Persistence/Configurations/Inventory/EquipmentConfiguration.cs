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

internal sealed class EquipmentConfiguration : IEntityTypeConfiguration<Equipment>
{
    public void Configure(EntityTypeBuilder<Equipment> b)
    {
        b.ToTable("equipment", t =>
        {
            t.HasCheckConstraint("ck_equipment_total_quantity", "total_quantity >= 0");
            t.HasCheckConstraint("ck_equipment_daily_rate", "daily_rate >= 0");
        });
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Sku).HasMaxLength(64);
        b.Property(x => x.UnitOfMeasure).HasMaxLength(20).HasDbDefault("unit");
        b.Property(x => x.TotalQuantity).HasDbDefault(0);
        b.Property(x => x.DailyRate).HasDbDefault(0m);
        b.Property(x => x.IsSerialized).HasDbDefault(false);
        b.Property(x => x.IsActive).HasDbDefault(true);
        b.RefersTo<Equipment, EquipmentCategory>(x => x.CategoryId);
        b.HasIndex(x => x.Sku).IsUnique().HasFilter("deleted_at IS NULL").HasDatabaseName("ux_equipment_sku");
        b.HasIndex(x => x.CategoryId);
    }
}
