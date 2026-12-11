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

namespace EventFlow.Infrastructure.Persistence.Configurations.Access;

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> b)
    {
        b.ToTable("permissions", t => t.HasCheckConstraint("ck_permissions_code_format", @"code ~ '^[a-z_]+\.[a-z_]+$'"));
        b.Property(x => x.Code).HasMaxLength(100);
        b.Property(x => x.Module).HasMaxLength(50);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_permissions_code");
        b.HasIndex(x => x.Module);
    }
}
