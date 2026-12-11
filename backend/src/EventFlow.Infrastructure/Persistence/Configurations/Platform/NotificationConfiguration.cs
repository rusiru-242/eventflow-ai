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

namespace EventFlow.Infrastructure.Persistence.Configurations.Platform;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.Property(x => x.Type).HasMaxLength(100);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Data).IsJsonObject();
        b.RefersToUser(x => x.UserId);
        b.HasIndex(x => new { x.UserId, x.ReadAt, x.CreatedAt });
    }
}
