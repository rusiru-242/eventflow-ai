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

internal sealed class AiWorkflowStepConfiguration : IEntityTypeConfiguration<AiWorkflowStep>
{
    public void Configure(EntityTypeBuilder<AiWorkflowStep> b)
    {
        b.ToTable("ai_workflow_steps", t => t.HasCheckConstraint("ck_ai_workflow_steps_finished",
            "finished_at IS NULL OR (started_at IS NOT NULL AND finished_at >= started_at)"));
        b.Property(x => x.StepKey).HasMaxLength(100);
        b.Property(x => x.Agent).HasMaxLength(64);
        b.Property(x => x.Status).HasDbDefault(AiStepStatus.Pending);
        b.Property(x => x.Summary).IsJsonObject();
        b.RefersTo<AiWorkflowStep, AiWorkflow>(x => x.WorkflowId);
        b.HasIndex(x => new { x.WorkflowId, x.StepKey }).IsUnique().HasDatabaseName("ux_ai_workflow_steps_workflow_id_step_key");
    }
}
