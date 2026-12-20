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

internal sealed class BudgetItemConfiguration : IEntityTypeConfiguration<BudgetItem>
{
    public void Configure(EntityTypeBuilder<BudgetItem> b)
    {
        b.ToTable("budget_items", t =>
        {
            t.HasCheckConstraint("ck_budget_items_quantity", "quantity > 0");
            t.HasCheckConstraint("ck_budget_items_unit_cost", "unit_cost >= 0");
            t.HasCheckConstraint("ck_budget_items_amount", "amount >= 0");
            t.HasCheckConstraint("ck_budget_items_amount_consistent", "amount = round(quantity * unit_cost, 2)");
            t.HasCheckConstraint("ck_budget_items_ai_source", "source <> 'AIProposal' OR proposal_item_id IS NOT NULL");
            t.HasCheckConstraint("ck_budget_items_removed", "(removed_at IS NULL) = (removed_by IS NULL)");
        });
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.SourceRef).HasMaxLength(100);
        b.RefersToUser(x => x.RemovedBy);
        b.HasIndex(x => x.RemovedBy);
        b.HasIndex(x => new { x.BudgetId, x.SourceRef }).IsUnique()
            .HasFilter("source_ref IS NOT NULL AND removed_at IS NULL")
            .HasDatabaseName("ux_budget_items_budget_id_source_ref");
        b.Property(x => x.Quantity).HasPrecision(12, 2).HasDbDefault(1m);
        b.Property(x => x.Source).HasDbDefault(BudgetItemSource.Manual);
        b.RefersTo<BudgetItem, EventBudget>(x => x.BudgetId);
        b.RefersTo<BudgetItem, AiProposalItem>(x => x.ProposalItemId);
        b.HasIndex(x => new { x.BudgetId, x.Category });
        b.HasIndex(x => x.ProposalItemId);
        // Covering index for "sum of a budget's live lines" (over-limit filter, budget totals): an index-only scan.
        b.HasIndex(x => x.BudgetId, "ix_budget_items_live_amount").HasDatabaseName("ix_budget_items_live_amount").IncludeProperties(x => x.Amount).HasFilter("removed_at IS NULL");
    }
}
