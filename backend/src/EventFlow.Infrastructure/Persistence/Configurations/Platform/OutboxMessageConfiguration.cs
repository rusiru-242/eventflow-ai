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

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("outbox_messages", t => t.HasCheckConstraint("ck_outbox_messages_attempts", "attempts >= 0"));
        b.Property(x => x.Type).HasMaxLength(200);
        b.Property(x => x.Payload).IsJson();
        b.Property(x => x.Attempts).HasDbDefault(0);
        b.Property(x => x.NextAttemptAt).HasDbDefaultSql("now()");
        b.HasIndex(x => x.NextAttemptAt, "ix_outbox_messages_unprocessed").HasDatabaseName("ix_outbox_messages_unprocessed").HasFilter("processed_at IS NULL");
    }
}
