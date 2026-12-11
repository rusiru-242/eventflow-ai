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

namespace EventFlow.Infrastructure.Persistence.Configurations.Identity;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.ToTable("users", t => t.HasCheckConstraint("ck_users_access_failed_count", "access_failed_count >= 0"));
        b.Property(x => x.UserName).HasMaxLength(256).IsRequired();
        b.Property(x => x.NormalizedUserName).HasMaxLength(256).IsRequired();
        b.Property(x => x.Email).HasMaxLength(256).IsRequired();
        b.Property(x => x.NormalizedEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.PhoneNumber).HasMaxLength(32);
        b.Property(x => x.EmailConfirmed).HasDbDefault(false);
        b.Property(x => x.PhoneNumberConfirmed).HasDbDefault(false);
        b.Property(x => x.TwoFactorEnabled).HasDbDefault(false);
        b.Property(x => x.LockoutEnabled).HasDbDefault(true);
        b.Property(x => x.AccessFailedCount).HasDbDefault(0);
        b.HasIndex(x => x.NormalizedUserName).IsUnique().HasDatabaseName("ux_users_normalized_user_name");
        b.HasIndex(x => x.NormalizedEmail).IsUnique().HasDatabaseName("ux_users_normalized_email");
    }
}
