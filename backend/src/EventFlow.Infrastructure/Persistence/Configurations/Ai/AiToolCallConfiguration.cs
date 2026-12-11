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

internal sealed class AiToolCallConfiguration : IEntityTypeConfiguration<AiToolCall>
{
    public void Configure(EntityTypeBuilder<AiToolCall> b)
    {
        b.ToTable("ai_tool_calls", t =>
        {
            t.HasCheckConstraint("ck_ai_tool_calls_result_bytes", "result_bytes IS NULL OR result_bytes >= 0");
            t.HasCheckConstraint("ck_ai_tool_calls_duration_ms", "duration_ms IS NULL OR duration_ms >= 0");
        });
        b.Property(x => x.Agent).HasMaxLength(64);
        b.Property(x => x.ToolName).HasMaxLength(100);
        b.Property(x => x.Arguments).IsJsonObject();
        b.RefersTo<AiToolCall, AiWorkflow>(x => x.WorkflowId);
        b.HasIndex(x => new { x.WorkflowId, x.CalledAt });
    }
}
