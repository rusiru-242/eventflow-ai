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

namespace EventFlow.Infrastructure.Persistence.Configurations.Ai;

internal sealed class AiWorkflowConfiguration : IEntityTypeConfiguration<AiWorkflow>
{
    public void Configure(EntityTypeBuilder<AiWorkflow> b)
    {
        b.ToTable("ai_workflows", t =>
        {
            t.HasCheckConstraint("ck_ai_workflows_finished",
                "finished_at IS NULL OR (started_at IS NOT NULL AND finished_at >= started_at)");
            t.HasCheckConstraint("ck_ai_workflows_tokens_used", "tokens_used >= 0");
            t.HasCheckConstraint("ck_ai_workflows_progress_percent", "progress_percent BETWEEN 0 AND 100");
            t.HasCheckConstraint("ck_ai_workflows_attempt_count", "attempt_count >= 0");
            t.HasCheckConstraint("ck_ai_workflows_kind", "kind IN ('planning', 'venue_search', 'resource_search', 'budget_check')");
        });
        b.Property(x => x.Status).HasDbDefault(AiWorkflowStatus.Queued);
        b.Property(x => x.Kind).HasMaxLength(32).HasDefaultValue(AiWorkflowKinds.Planning);
        b.Property(x => x.Model).HasMaxLength(100);
        b.Property(x => x.TokensUsed).HasDbDefault(0);
        b.Property(x => x.ProgressStep).HasMaxLength(64);
        b.Property(x => x.ProgressPercent).HasDbDefault(0);
        b.Property(x => x.AttemptCount).HasDbDefault(0);
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.RefersTo<AiWorkflow, Event>(x => x.EventId);
        b.RefersTo<AiWorkflow, EventRequest>(x => x.EventRequestId);
        b.RefersToUser(x => x.TriggeredBy);
        b.HasIndex(x => x.EventId);
        b.HasIndex(x => x.EventRequestId);
        b.HasIndex(x => x.TriggeredBy);
        b.HasIndex(x => x.StartedAt, "ix_ai_workflows_active").HasDatabaseName("ix_ai_workflows_active").HasFilter("status IN ('Queued', 'Running')");
        b.HasIndex(x => new { x.EventId, x.Kind }, "ux_ai_workflows_one_active_per_event_kind").HasDatabaseName("ux_ai_workflows_one_active_per_event_kind").IsUnique().HasFilter("status IN ('Queued', 'Running')");
    }
}
