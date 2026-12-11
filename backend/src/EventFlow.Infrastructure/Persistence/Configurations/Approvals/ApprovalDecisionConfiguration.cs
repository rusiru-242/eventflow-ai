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

namespace EventFlow.Infrastructure.Persistence.Configurations.Approvals;

internal sealed class ApprovalDecisionConfiguration : IEntityTypeConfiguration<ApprovalDecision>
{
    public void Configure(EntityTypeBuilder<ApprovalDecision> b)
    {
        b.ToTable("approval_decisions", t => t.HasCheckConstraint("ck_approval_decisions_comment",
            "decision = 'Approve' OR (comment IS NOT NULL AND length(btrim(comment)) > 0)"));
        b.Property(x => x.IsOverride).HasDbDefault(false);
        b.RefersTo<ApprovalDecision, ApprovalRequest>(x => x.RequestId);
        b.RefersToUser(x => x.ApproverId);
        b.RefersTo<ApprovalDecision, ApplicationRole>(x => x.RoleId);
        b.HasIndex(x => new { x.RequestId, x.ApproverId }).IsUnique().HasDatabaseName("ux_approval_decisions_request_id_approver_id");
        b.HasIndex(x => x.ApproverId);
        b.HasIndex(x => x.RoleId);
    }
}
