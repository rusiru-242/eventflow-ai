using System.Data.Common;
using System.Text.Json;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// Delivers the outbox (docs/SYSTEM_ARCHITECTURE.md, Outbox dispatcher). Each batch, in one transaction:
/// <list type="number">
/// <item>claims due messages with <c>FOR UPDATE SKIP LOCKED</c> (several API instances share the work, none twice);</item>
/// <item>per message, under a savepoint: routes it to recipients, writes in-app <c>notifications</c> rows and one
/// <c>notification.email</c> outbox message per e-mail recipient (preferences applied), and sets <c>processed_at</c>;
/// a <c>notification.email</c> message is sent through <see cref="IEmailSender"/>. Likewise one
/// <c>notification.push</c> message per active device, sent through <see cref="IPushSender"/>;</item>
/// <item>on failure: rolls back to the savepoint, increments <c>attempts</c>, stores a sanitized <c>last_error</c> and
/// moves <c>next_attempt_at</c> back exponentially. After <see cref="NotificationOptions.MaxAttempts"/> the message stays
/// unprocessed (dead letter). An unknown type is dead-lettered at once.</item>
/// </list>
/// After the commit the new notifications are pushed live. Rows are never deleted here (CleanupProcessedOutbox
/// removes old processed rows; the approval reminder job reads earlier reminders from the outbox).
/// </summary>
public sealed partial class OutboxDispatcherJob(
    OutboxSignal signal,
    TimeProvider timeProvider,
    IOptions<NotificationOptions> options,
    IOptions<AppLinkOptions> links,
    ILogger<OutboxDispatcherJob> logger) : IConcurrentJob, ITriggeredJob
{
    public const string JobName = "OutboxDispatcher";
    private const string Savepoint = "outbox_message";
    private const int MaxErrorLength = 500;
    private long lastDeadLetters = -1;

    public string Name => JobName;

    public IJobTrigger Trigger => signal;

    public async Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<EventFlowDbContext>();
        var router = new OutboxRouter(db);
        var email = services.GetRequiredService<IEmailSender>();
        var push = services.GetRequiredService<IPushSender>();
        var settings = options.Value;
        var created = new List<Notification>();

        var claimed = await db.InTransactionAsync(async ct =>
        {
            created.Clear(); // the execution strategy may retry the whole transaction
            db.ChangeTracker.Clear();
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var batch = await db.OutboxMessages.FromSql(
                    $"""
                     SELECT * FROM outbox_messages
                      WHERE processed_at IS NULL AND next_attempt_at <= {now} AND attempts < {settings.MaxAttempts}
                        AND type <> {AiMessageTypes.RunRequested}
                      ORDER BY next_attempt_at, id
                      LIMIT {batchSize}
                      FOR UPDATE SKIP LOCKED
                     """)
                .ToListAsync(ct);

            var transaction = db.Database.CurrentTransaction!;
            foreach (var message in batch)
            {
                await transaction.CreateSavepointAsync(Savepoint, ct);
                try
                {
                    var notifications = await DeliverAsync(db, router, email, push, message, now, ct);
                    message.ProcessedAt = now;
                    message.LastError = null;
                    await db.SaveChangesAsync(ct);
                    await transaction.ReleaseSavepointAsync(Savepoint, ct);
                    created.AddRange(notifications);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    await transaction.RollbackToSavepointAsync(Savepoint, ct);
                    Forget(db, message);
                    var unknown = ex is UnknownTypeException;
                    message.Attempts = unknown ? Math.Max(settings.MaxAttempts, message.Attempts + 1) : message.Attempts + 1;
                    message.LastError = Sanitize(ex);
                    message.NextAttemptAt = now + settings.Backoff(message.Attempts);
                    await db.SaveChangesAsync(ct);
                    LogFailed(logger, message.Id, message.Type, message.Attempts, settings.MaxAttempts, message.LastError);
                }
            }

            return batch.Count;
        }, cancellationToken);

        await PushAsync(services, db, created, cancellationToken);
        await ReportDeadLettersAsync(db, settings.MaxAttempts, cancellationToken);
        return new JobBatchResult(claimed, claimed == batchSize);
    }

    /// <summary>Writes the notification rows (and e-mail and push messages) of one message, or sends one of them.</summary>
    private async Task<List<Notification>> DeliverAsync(
        EventFlowDbContext db, OutboxRouter router, IEmailSender email, IPushSender push, OutboxMessage message, DateTime now,
        CancellationToken ct)
    {
        if (message.Type == NotificationCatalog.PushMessageType)
        {
            await SendPushAsync(db, push, message.Payload, now, ct);
            return [];
        }

        if (message.Type == NotificationCatalog.EmailMessageType)
        {
            await SendEmailAsync(db, email, message.Payload, ct);
            return [];
        }

        var planned = await router.RouteAsync(message.Type, message.Payload, ct) ?? throw new UnknownTypeException(message.Type);
        var users = planned.Select(p => p.UserId).Distinct().ToList();
        var preferences = (await db.NotificationPreferences.AsNoTracking().Where(p => users.Contains(p.UserId)).ToListAsync(ct))
            .ToLookup(p => p.UserId);
        // Devices of sessions that are still alive: an expired login stops receiving pushes.
        var devices = push.IsConfigured
            ? (await db.DeviceTokens.AsNoTracking()
                .Where(d => users.Contains(d.UserId) && d.RevokedAt == null &&
                            (d.SessionId == null || db.RefreshTokens.Any(t =>
                                t.FamilyId == d.SessionId && t.RevokedAt == null && t.ExpiresAt > now)))
                .Select(d => new { d.UserId, d.Id }).ToListAsync(ct)).ToLookup(d => d.UserId, d => d.Id)
            : Enumerable.Empty<Guid>().ToLookup(_ => Guid.Empty);

        var notifications = new List<Notification>();
        foreach (var item in planned)
        {
            var mine = preferences[item.UserId].ToList();
            Guid? notificationId = null;
            if (NotificationCatalog.IsEnabled(mine, NotificationChannel.InApp, message.Type))
            {
                var data = new Dictionary<string, object?>(item.Data, StringComparer.Ordinal) { ["outboxMessageId"] = message.Id };
                var notification = new Notification
                {
                    UserId = item.UserId,
                    Type = message.Type,
                    Title = Truncate(item.Title, 200),
                    Body = item.Body,
                    Data = JsonSerializer.Serialize(data, NotificationService.Json),
                };
                db.Notifications.Add(notification);
                notifications.Add(notification);
                notificationId = notification.Id;
            }

            if (NotificationCatalog.IsEnabled(mine, NotificationChannel.Email, message.Type))
            {
                Outbox.Add(db, NotificationCatalog.EmailMessageType, new
                {
                    userId = item.UserId, notificationType = message.Type, sourceMessageId = message.Id,
                    title = item.Title, body = item.Body, link = item.Link,
                }, now);
            }

            if (NotificationCatalog.IsEnabled(mine, NotificationChannel.Push, message.Type))
            {
                foreach (var deviceId in devices[item.UserId])
                {
                    Outbox.Add(db, NotificationCatalog.PushMessageType, new
                    {
                        userId = item.UserId, deviceId, notificationId = notificationId ?? message.Id,
                        notificationType = message.Type, sourceMessageId = message.Id,
                        title = item.Title, body = item.Body, link = item.Link,
                    }, now);
                }
            }
        }

        return notifications;
    }

    private static async Task SendPushAsync(
        EventFlowDbContext db, IPushSender push, string payload, DateTime now, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(payload);
        var p = document.RootElement;
        var deviceId = p.GetProperty("deviceId").GetGuid();
        var userId = p.GetProperty("userId").GetGuid();
        var token = await db.DeviceTokens.AsNoTracking()
            .Where(d => d.Id == deviceId && d.UserId == userId && d.RevokedAt == null)
            .Select(d => d.Token).FirstOrDefaultAsync(ct);
        if (token is null)
        {
            return; // revoked since the fan-out: nothing to send
        }

        var link = p.TryGetProperty("link", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        var result = await push.SendAsync(
            new PushMessage(token, p.GetProperty("notificationId").GetGuid(), p.GetProperty("notificationType").GetString()!,
                p.GetProperty("title").GetString() ?? "", p.GetProperty("body").GetString() ?? "", link),
            ct);
        if (result == PushResult.InvalidToken)
        {
            await DeviceService.RevokeAsync(db.DeviceTokens.Where(d => d.Id == deviceId), now, ct);
        }
    }

    private async Task SendEmailAsync(EventFlowDbContext db, IEmailSender email, string payload, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(payload);
        var p = document.RootElement;
        var userId = p.GetProperty("userId").GetGuid();
        var address = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(address))
        {
            return; // the account is gone or has no address: nothing to send
        }

        var settings = new PlatformSettings(db);
        if (await settings.ValueAsync<bool?>(PlatformSettings.EmailEnabledKey, ct) == false)
        {
            return; // an administrator turned notification e-mails off: the message is done, nothing is sent
        }

        var link = p.TryGetProperty("link", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        await email.SendAsync(
            EmailTemplates.Render(address, p.GetProperty("title").GetString() ?? "", p.GetProperty("body").GetString() ?? "", link,
                links.Value.PublicWebUrl,
                await settings.ValueAsync<string>(PlatformSettings.PlatformNameKey, ct) ?? PlatformSettings.DefaultPlatformName,
                await settings.ValueAsync<string>(PlatformSettings.ContactEmailKey, ct)),
            ct);
    }

    /// <summary>Pushes the committed notifications with each user's new unread count. Failures are only logged.</summary>
    private async Task PushAsync(IServiceProvider services, EventFlowDbContext db, List<Notification> created, CancellationToken ct)
    {
        if (created.Count == 0)
        {
            return;
        }

        var publisher = services.GetRequiredService<INotificationPublisher>();
        try
        {
            var users = created.Select(n => n.UserId).Distinct().ToList();
            var unread = await db.Notifications.AsNoTracking().Where(n => users.Contains(n.UserId) && n.ReadAt == null)
                .GroupBy(n => n.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            foreach (var notification in created)
            {
                await publisher.NotificationCreatedAsync(notification.UserId, NotificationService.ToResponse(notification),
                    unread.GetValueOrDefault(notification.UserId), ct);
            }
        }
#pragma warning disable CA1031 // The rows are committed; a failed live push must not fail the batch (clients refetch).
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogPushFailed(logger, ex);
        }
    }

    /// <summary>Logs the dead-letter count when it changes (also reported by the outbox health check).</summary>
    private async Task ReportDeadLettersAsync(EventFlowDbContext db, int maxAttempts, CancellationToken ct)
    {
        var count = await OutboxHealth.DeadLettersAsync(db, maxAttempts, ct);
        if (Interlocked.Exchange(ref lastDeadLetters, count) != count && count > 0)
        {
            LogDeadLetters(logger, count);
        }
    }

    /// <summary>Drops everything the failed attempt added and restores the message's claimed values.</summary>
    private static void Forget(EventFlowDbContext db, OutboxMessage message)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
            else if (entry.Entity != message && entry.State != EntityState.Unchanged)
            {
                entry.State = EntityState.Detached;
            }
        }

        var tracked = db.Entry(message);
        tracked.CurrentValues.SetValues(tracked.OriginalValues);
        tracked.State = EntityState.Unchanged;
    }

    /// <summary>A short, single-line error without connection details or payload values.</summary>
    internal static string Sanitize(Exception ex)
    {
        var text = ex switch
        {
            UnknownTypeException u => u.Message,
            DbException db => $"Database error ({db.GetType().Name}{(db.SqlState is { } state ? $", SQLSTATE {state}" : "")}).",
            DbUpdateException { InnerException: DbException db } => $"Database error ({db.GetType().Name}{(db.SqlState is { } state ? $", SQLSTATE {state}" : "")}).",
            _ => $"{ex.GetType().Name}: {ex.Message}",
        };
        text = text.ReplaceLineEndings(" ");
        return Truncate(text, MaxErrorLength);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Outbox message {MessageId} ({Type}) failed, attempt {Attempts} of {MaxAttempts}: {Error}")]
    private static partial void LogFailed(ILogger logger, Guid messageId, string type, int attempts, int maxAttempts, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live notification push failed; clients will see the rows when they refresh")]
    private static partial void LogPushFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox has {Count} dead-letter messages (attempts exhausted); see outbox_messages.last_error")]
    private static partial void LogDeadLetters(ILogger logger, long count);

#pragma warning disable CA1032, CA1064 // Private control-flow exception: never leaves this class.
    private sealed class UnknownTypeException(string type) : Exception($"Unknown outbox message type '{type}': no handler.");
#pragma warning restore CA1032, CA1064
}
