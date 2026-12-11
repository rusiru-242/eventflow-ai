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

internal sealed class EventBudgetConfiguration : IEntityTypeConfiguration<EventBudget>
{
    public void Configure(EntityTypeBuilder<EventBudget> b)
    {
        b.ToTable("event_budgets", t =>
        {
            t.HasCheckConstraint("ck_event_budgets_total_limit", "total_limit >= 0");
            t.HasCheckConstraint("ck_event_budgets_locked", "(status = 'Locked') = (locked_at IS NOT NULL)");
        });
        b.Property(x => x.Status).HasDbDefault(BudgetStatus.Draft);
        b.RefersTo<EventBudget, Event>(x => x.EventId);
        b.RefersToUser(x => x.LockedBy);
        b.HasIndex(x => x.EventId).IsUnique().HasDatabaseName("ux_event_budgets_event_id");
        b.HasIndex(x => x.LockedBy);
    }
}
