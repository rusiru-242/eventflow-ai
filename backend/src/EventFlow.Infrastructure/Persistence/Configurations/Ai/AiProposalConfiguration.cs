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

internal sealed class AiProposalConfiguration : IEntityTypeConfiguration<AiProposal>
{
    public void Configure(EntityTypeBuilder<AiProposal> b)
    {
        b.ToTable("ai_proposals", t =>
        {
            t.HasCheckConstraint("ck_ai_proposals_version", "version > 0");
            t.HasCheckConstraint("ck_ai_proposals_executed", "(status = 'Executed') = (executed_at IS NOT NULL)");
        });
        b.Property(x => x.SchemaVersion).HasMaxLength(20);
        b.Property(x => x.Payload).IsJson();
        b.Property(x => x.Status).HasDbDefault(AiProposalStatus.Draft);
        b.RefersTo<AiProposal, AiWorkflow>(x => x.WorkflowId);
        b.RefersTo<AiProposal, Event>(x => x.EventId);
        b.RefersToUser(x => x.ExecutedBy);
        b.HasIndex(x => new { x.EventId, x.Version }).IsUnique().HasDatabaseName("ux_ai_proposals_event_id_version");
        b.HasIndex(x => x.WorkflowId);
        b.HasIndex(x => x.ExecutedBy);
    }
}
