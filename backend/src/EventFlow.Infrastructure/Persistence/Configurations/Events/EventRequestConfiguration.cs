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

namespace EventFlow.Infrastructure.Persistence.Configurations.Events;

internal sealed class EventRequestConfiguration : IEntityTypeConfiguration<EventRequest>
{
    public void Configure(EntityTypeBuilder<EventRequest> b)
    {
        b.ToTable("event_requests", t =>
        {
            t.HasCheckConstraint("ck_event_requests_version", "version > 0");
            t.HasCheckConstraint("ck_event_requests_expected_attendance", "expected_attendance >= 0");
            t.HasCheckConstraint("ck_event_requests_budget_limit", "budget_limit IS NULL OR budget_limit >= 0");
            t.HasCheckConstraint("ck_event_requests_budget_currency", "(budget_limit IS NULL) = (currency IS NULL)");
        });
        b.Property(x => x.Requirements).IsJsonObject();
        b.RefersTo<EventRequest, Event>(x => x.EventId);
        b.RefersToUser(x => x.SubmittedBy);
        b.HasIndex(x => new { x.EventId, x.Version }).IsUnique().HasDatabaseName("ux_event_requests_event_id_version");
        b.HasIndex(x => x.SubmittedBy);
    }
}
