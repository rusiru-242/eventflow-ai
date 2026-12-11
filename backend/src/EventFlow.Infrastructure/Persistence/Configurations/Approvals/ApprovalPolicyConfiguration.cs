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

internal sealed class ApprovalPolicyConfiguration : IEntityTypeConfiguration<ApprovalPolicy>
{
    public void Configure(EntityTypeBuilder<ApprovalPolicy> b)
    {
        b.ToTable("approval_policies", t => t.HasCheckConstraint("ck_approval_policies_min_approvals", "min_approvals >= 1"));
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Condition).IsJsonObject();
        b.Property(x => x.MinApprovals).HasDbDefault(1);
        b.Property(x => x.SortOrder).HasDbDefault(100);
        b.Property(x => x.IsActive).HasDbDefault(true);
        b.RefersTo<ApprovalPolicy, ApplicationRole>(x => x.RequiredRoleId);
        b.HasIndex(x => x.RequiredRoleId);
        b.HasIndex(x => new { x.AppliesTo, x.SortOrder }, "ix_approval_policies_active").HasDatabaseName("ix_approval_policies_active").HasFilter("is_active");
    }
}
