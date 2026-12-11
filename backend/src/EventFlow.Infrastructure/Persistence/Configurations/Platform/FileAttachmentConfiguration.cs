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

internal sealed class FileAttachmentConfiguration : IEntityTypeConfiguration<FileAttachment>
{
    public void Configure(EntityTypeBuilder<FileAttachment> b)
    {
        b.ToTable("file_attachments", t => t.HasCheckConstraint("ck_file_attachments_size_bytes", "size_bytes > 0"));
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.FileName).HasMaxLength(255);
        b.Property(x => x.ContentType).HasMaxLength(127);
        b.Property(x => x.StorageKey).HasMaxLength(500);
        b.RefersToUser(x => x.OwnerId);
        b.HasIndex(x => x.StorageKey).IsUnique().HasDatabaseName("ux_file_attachments_storage_key");
        b.HasIndex(x => new { x.EntityType, x.EntityId }, "ix_file_attachments_entity").HasDatabaseName("ix_file_attachments_entity");
        b.HasIndex(x => x.OwnerId);
    }
}
