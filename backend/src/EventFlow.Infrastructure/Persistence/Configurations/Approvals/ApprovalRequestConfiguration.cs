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

internal sealed class ApprovalRequestConfiguration : IEntityTypeConfiguration<ApprovalRequest>
{
    public void Configure(EntityTypeBuilder<ApprovalRequest> b)
    {
        b.ToTable("approval_requests", t =>
        {
            t.HasCheckConstraint("ck_approval_requests_min_approvals", "min_approvals >= 1");
            t.HasCheckConstraint("ck_approval_requests_closed", "(status = 'Pending') = (closed_at IS NULL)");
        });
        b.Property(x => x.Status).HasDbDefault(ApprovalRequestStatus.Pending);
        b.RefersTo<ApprovalRequest, Event>(x => x.EventId);
        b.RefersTo<ApprovalRequest, AiProposal>(x => x.ProposalId);
        b.RefersTo<ApprovalRequest, ApprovalPolicy>(x => x.PolicyId);
        b.RefersTo<ApprovalRequest, ApplicationRole>(x => x.RequiredRoleId);
        b.RefersToUser(x => x.RequestedBy);
        b.HasIndex(x => x.EventId, "ux_approval_requests_one_pending_per_event").HasDatabaseName("ux_approval_requests_one_pending_per_event").IsUnique().HasFilter("status = 'Pending'");
        b.HasIndex(x => x.EventId);
        b.HasIndex(x => x.ProposalId);
        b.HasIndex(x => x.PolicyId);
        b.HasIndex(x => x.RequiredRoleId);
        b.HasIndex(x => x.RequestedBy);
        b.HasIndex(x => new { x.RequiredRoleId, x.RequestedAt }, "ix_approval_requests_pending").HasDatabaseName("ix_approval_requests_pending").HasFilter("status = 'Pending'");
    }
}
