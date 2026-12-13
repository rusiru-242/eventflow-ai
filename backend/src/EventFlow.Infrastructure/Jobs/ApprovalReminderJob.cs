using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Reminds reviewers of pending approval requests: a request Pending for longer than <c>Approvals:ReminderAfter</c>
/// (24 h) gets an <c>approval.reminder</c> outbox message, and another each time that period passes without one. The
/// last reminder is found from the outbox itself (<c>payload-&gt;&gt;'approvalRequestId'</c>), so no column is needed.
/// The batch runs under the job's advisory lock in one transaction, so two API instances never send the same reminder.
/// </summary>
public sealed class ApprovalReminderJob(TimeProvider timeProvider, IOptions<ApprovalOptions> options) : IRecurringJob
{
    public const string JobName = "ApprovalReminders";

    public string Name => JobName;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var hours = await new PlatformSettings(db).ValueAsync<int?>(PlatformSettings.ReminderHoursKey, cancellationToken);
        var cutoff = now - (hours is { } h ? TimeSpan.FromHours(h) : options.Value.ReminderAfter);
        var due = await RawSql.QueryAsync(db,
            """
            SELECT r.id, r.event_id, r.required_role_id, r.requested_at,
                   (SELECT count(*) FROM outbox_messages o
                     WHERE o.type = @p2 AND o.payload->>'approvalRequestId' = r.id::text) AS sent
              FROM approval_requests r
             WHERE r.status = 'Pending' AND r.requested_at <= @p0
               AND NOT EXISTS (SELECT 1 FROM outbox_messages o
                                WHERE o.type = @p2 AND o.payload->>'approvalRequestId' = r.id::text AND o.occurred_at > @p0)
             ORDER BY r.requested_at, r.id
             LIMIT @p1
            """,
            [cutoff, batchSize, OutboxTypes.ApprovalReminder],
            r => new { Id = r.GetGuid(0), EventId = r.GetGuid(1), RoleId = r.GetGuid(2), RequestedAt = r.GetDateTime(3), Sent = r.GetInt64(4) },
            cancellationToken);

        foreach (var request in due)
        {
            Outbox.Add(db, OutboxTypes.ApprovalReminder, new
            {
                approvalRequestId = request.Id, eventId = request.EventId, requiredRoleId = request.RoleId,
                pendingSince = DateTime.SpecifyKind(request.RequestedAt, DateTimeKind.Utc), reminderNumber = request.Sent + 1,
            }, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return new JobBatchResult(due.Count, due.Count == batchSize);
    }
}
