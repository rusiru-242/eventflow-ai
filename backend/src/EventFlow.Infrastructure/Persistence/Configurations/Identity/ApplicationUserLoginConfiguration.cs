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

internal sealed class ApplicationUserLoginConfiguration : IEntityTypeConfiguration<ApplicationUserLogin>
{
    public void Configure(EntityTypeBuilder<ApplicationUserLogin> b)
    {
        b.ToTable("user_logins");
        b.Property(x => x.LoginProvider).HasMaxLength(128);
        b.Property(x => x.ProviderKey).HasMaxLength(128);
        b.Property(x => x.ProviderDisplayName).HasMaxLength(256);
        b.HasIndex(x => x.UserId);
    }
}
