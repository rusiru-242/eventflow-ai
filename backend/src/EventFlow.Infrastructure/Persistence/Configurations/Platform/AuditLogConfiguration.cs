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

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.Property(x => x.Action).HasMaxLength(100);
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(100);
        b.Property(x => x.Changes).IsJsonObject();
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.RefersToUser(x => x.ActorId);
        b.HasIndex(x => new { x.EntityType, x.EntityId, x.OccurredAt }, "ix_audit_logs_entity").HasDatabaseName("ix_audit_logs_entity");
        b.HasIndex(x => new { x.ActorId, x.OccurredAt });
        b.HasIndex(x => x.CorrelationId);
        b.HasIndex(x => x.OccurredAt).HasMethod("brin");
        // The newest-first audit screen reads a page in index order instead of sorting every row (Phase 18, docs/PERFORMANCE_REPORT.md).
        b.HasIndex(x => new { x.OccurredAt, x.Id }, "ix_audit_logs_occurred_at_id").HasDatabaseName("ix_audit_logs_occurred_at_id").IsDescending(true, true);
    }
}
