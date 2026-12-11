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

namespace EventFlow.Infrastructure.Persistence.Configurations.Budgeting;

internal sealed class BudgetRuleConfiguration : IEntityTypeConfiguration<BudgetRule>
{
    public void Configure(EntityTypeBuilder<BudgetRule> b)
    {
        b.ToTable("budget_rules", t => t.HasCheckConstraint("ck_budget_rules_code_format", "code ~ '^[A-Z0-9_]+$'"));
        b.Property(x => x.Code).HasMaxLength(100);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Parameters).IsJsonObject();
        b.Property(x => x.IsActive).HasDbDefault(true);
        b.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_budget_rules_code");
    }
}
