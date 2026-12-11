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

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> b)
    {
        b.ToTable("expenses", t => t.HasCheckConstraint("ck_expenses_amount", "amount > 0"));
        b.Property(x => x.Description).HasMaxLength(500);
        b.RefersTo<Expense, EventBudget>(x => x.BudgetId);
        b.RefersTo<Expense, BudgetItem>(x => x.BudgetItemId);
        b.RefersToUser(x => x.RecordedBy);
        b.RefersTo<Expense, FileAttachment>(x => x.ReceiptAttachmentId);
        b.HasIndex(x => new { x.BudgetId, x.IncurredAt });
        b.HasIndex(x => x.BudgetItemId);
        b.HasIndex(x => x.RecordedBy);
        b.HasIndex(x => x.ReceiptAttachmentId);
    }
}
