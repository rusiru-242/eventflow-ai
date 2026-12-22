using System.Reflection;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Notifications;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Admin;

/// <summary>GET /admin/overview and /admin/system-health. Counts only: no secrets and no connection details.</summary>
public sealed class AdminOverviewService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, VenueAccess venues, EquipmentStock stock, AuditLogService auditLogs,
    JobStatusRegistry jobRuns, IOptionsMonitor<JobOptions> jobOptions, IOptions<NotificationOptions> notificationOptions,
    TimeProvider timeProvider, Email.EmailStatus emailStatus, IOptions<Email.EmailOptions> emailOptions)
{
    /// <summary>Holding any of these opens the admin area (the web app's staff portal).</summary>
    public static IReadOnlyList<string> AreaPermissions { get; } =
    [
        Permissions.Events.ReadAny, Permissions.Users.Manage, Permissions.Roles.Manage, Permissions.Venues.Manage,
        Permissions.Equipment.Manage, Permissions.Approvals.DecideAssigned, Permissions.Approvals.Override,
        Permissions.Budgets.ReadAny, Permissions.BudgetRules.Manage, Permissions.ApprovalPolicies.Manage, Permissions.Audit.Read,
        Permissions.Settings.Manage, Permissions.Ai.Monitor, Permissions.ContactMessages.Manage,
    ];

    public static readonly TimeSpan ExpiringWithin = TimeSpan.FromHours(48);

    public async Task<AdminOverviewResponse> OverviewAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        bool Has(string permission) => currentUser.HasPermission(permission);

        List<RoleUserCount>? users = null;
        if (Has(Permissions.Users.Manage))
        {
            users = (await db.Roles.AsNoTracking().OrderBy(r => r.Name)
                    .Select(r => new { r.Name, Count = db.UserRoles.Count(ur => ur.RoleId == r.Id) }).ToListAsync(ct))
                .Select(r => new RoleUserCount(r.Name!, r.Count)).ToList();
        }

        List<EventStatusCount>? events = null;
        if (Has(Permissions.Events.ReadAny))
        {
            events = (await db.Events.AsNoTracking().GroupBy(e => e.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                .OrderBy(x => x.Key).Select(x => new EventStatusCount(x.Key, x.Count)).ToList();
        }

        int? approvals = null;
        if (Has(Permissions.Approvals.DecideAssigned) || Has(Permissions.Approvals.Override))
        {
            approvals = await db.ApprovalRequests.AsNoTracking().CountAsync(r => r.Status == ApprovalRequestStatus.Pending, ct);
        }

        var until = now + ExpiringWithin;
        int? venueHolds = null;
        if (Has(Permissions.Reservations.ReadAny))
        {
            var query = db.VenueReservations.AsNoTracking()
                .Where(r => r.Status == BookingStatus.Held && r.HoldExpiresAt > now && r.HoldExpiresAt <= until);
            // A venue manager counts the holds of their own (and unassigned) venues only.
            if (Has(Permissions.Venues.Manage) && !venues.IsSystemAdministrator)
            {
                var mine = venues.Manageable().Select(v => v.Id);
                query = query.Where(r => mine.Contains(r.VenueId));
            }

            venueHolds = await query.CountAsync(ct);
        }

        int? equipmentHolds = null;
        int? shortages = null;
        if (Has(Permissions.Allocations.ReadAny))
        {
            equipmentHolds = await db.ResourceAllocations.AsNoTracking()
                .CountAsync(a => a.Status == BookingStatus.Held && a.HoldExpiresAt > now && a.HoldExpiresAt <= until, ct);
            shortages = (await stock.ShortagesAsync(null, now, now.AddDays(365), now, ct)).Count;
        }

        var outbox = Has(Permissions.Settings.Manage) || Has(Permissions.Ai.Monitor) ? await OutboxAsync(ct) : null;
        var activity = Has(Permissions.Audit.Read) ? await auditLogs.RecentAsync(10, ct) : null;

        return new AdminOverviewResponse(users, events, approvals,
            venueHolds is null && equipmentHolds is null ? null : new ExpiringHolds(venueHolds, equipmentHolds), shortages, outbox,
            activity, now);
    }

    public async Task<SystemHealthResponse> HealthAsync(CancellationToken ct)
    {
        var healthy = await db.Database.CanConnectAsync(ct);
        var jobs = JobsDependencyInjection.JobNames.Select(name =>
        {
            var settings = jobOptions.Get(name);
            var run = jobRuns.Get(name);
            return new JobHealth(name, settings.Enabled, settings.Interval.TotalSeconds, run?.StartedAt, run?.FinishedAt, run?.Outcome,
                run?.ItemsProcessed);
        }).ToList();
        var version = typeof(AdminOverviewService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown";
        return new SystemHealthResponse(version, healthy, healthy ? await OutboxAsync(ct) : new OutboxCounts(0, 0), jobs,
            new EmailDeliveryInfo(emailOptions.Value.IsConfigured ? "Configured" : "Disabled", emailStatus.Sent, emailStatus.Failed, emailStatus.Dropped),
            "Job runs are those of the API instance that answered, since it started.", timeProvider.GetUtcNow().UtcDateTime);
    }

    private async Task<OutboxCounts> OutboxAsync(CancellationToken ct)
    {
        var max = notificationOptions.Value.MaxAttempts;
        var pending = await db.OutboxMessages.AsNoTracking().CountAsync(m => m.ProcessedAt == null && m.Attempts < max, ct);
        return new OutboxCounts(pending, await OutboxHealth.DeadLettersAsync(db, max, ct));
    }
}
