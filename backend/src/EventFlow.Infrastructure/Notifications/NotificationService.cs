using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// The caller's own in-app notifications and notification preferences. Another user's notification answers 404.
/// Marking read pushes the new unread count to the caller's other open tabs and devices.
/// </summary>
public sealed class NotificationService(EventFlowDbContext db, ICurrentUserAccessor currentUser, INotificationPublisher publisher, TimeProvider timeProvider)
{
    public const int MaxPreferenceChanges = 100;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    public async Task<PagedResponse<NotificationResponse>> ListAsync(bool unreadOnly, PageRequest page, CancellationToken ct)
    {
        var userId = UserId;
        var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (unreadOnly)
        {
            mine = mine.Where(n => n.ReadAt == null);
        }

        var total = await mine.CountAsync(ct);
        var rows = await mine.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return PagedResponse<NotificationResponse>.Create([.. rows.Select(ToResponse)], page, total);
    }

    public Task<int> UnreadCountAsync(CancellationToken ct) => UnreadAsync(UserId, ct);

    public async Task<NotificationResponse> MarkReadAsync(Guid id, CancellationToken ct)
    {
        var userId = UserId;
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct)
                           ?? throw ProblemException.NotFound("The notification does not exist.");
        if (notification.ReadAt is null)
        {
            notification.ReadAt = timeProvider.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            await publisher.UnreadCountChangedAsync(userId, await UnreadAsync(userId, ct), ct);
        }

        return ToResponse(notification);
    }

    public async Task<MarkAllReadResponse> MarkAllReadAsync(CancellationToken ct)
    {
        var userId = UserId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var marked = await db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now).SetProperty(n => n.UpdatedAt, now), ct);
        var unread = await UnreadAsync(userId, ct);
        if (marked > 0)
        {
            await publisher.UnreadCountChangedAsync(userId, unread, ct);
        }

        return new MarkAllReadResponse(marked, unread);
    }

    /// <summary>
    /// Every channel × type that applies to the caller (<see cref="NotificationCatalog.TypesFor"/>: attendee types for
    /// everyone, the others by permission), and the channel wildcards, with the effective value.
    /// </summary>
    public async Task<NotificationPreferencesResponse> PreferencesAsync(CancellationToken ct)
    {
        var userId = UserId;
        var types = NotificationCatalog.TypesFor(currentUser.HasPermission);
        var rows = await db.NotificationPreferences.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(ct);
        var items = new List<NotificationPreferenceItem>();
        foreach (var channel in NotificationCatalog.Channels)
        {
            var wildcard = rows.FirstOrDefault(r => r.Channel == channel && r.Type == NotificationCatalog.AnyType);
            if (wildcard is not null)
            {
                items.Add(new NotificationPreferenceItem(channel, NotificationCatalog.AnyType, wildcard.Enabled, false));
            }

            foreach (var type in types)
            {
                var exact = rows.Any(r => r.Channel == channel && r.Type == type);
                items.Add(new NotificationPreferenceItem(channel, type, NotificationCatalog.IsEnabled(rows, channel, type), !exact && wildcard is null));
            }
        }

        return new NotificationPreferencesResponse(NotificationCatalog.Channels, types, items);
    }

    /// <summary>Upserts the given preferences (others stay as they are). Only the types that apply to the caller are accepted.</summary>
    public async Task<NotificationPreferencesResponse> UpdatePreferencesAsync(IReadOnlyList<NotificationPreferenceChange> changes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var allowed = NotificationCatalog.TypesFor(currentUser.HasPermission);
        if (changes.Count is 0 or > MaxPreferenceChanges)
        {
            errors["items"] = [$"Send between 1 and {MaxPreferenceChanges} preferences."];
        }

        for (var i = 0; i < changes.Count; i++)
        {
            var c = changes[i];
            if (!NotificationCatalog.Channels.Contains(c.Channel))
            {
                errors[$"items[{i}].channel"] = [$"Channel must be one of {string.Join(", ", NotificationCatalog.Channels)}."];
            }

            if (c.Type != NotificationCatalog.AnyType && !NotificationCatalog.IsKnownType(c.Type))
            {
                errors[$"items[{i}].type"] = ["Unknown notification type. Use * or one of the types GET returns."];
            }
            else if (c.Type != NotificationCatalog.AnyType && !allowed.Contains(c.Type, StringComparer.Ordinal))
            {
                errors[$"items[{i}].type"] = ["This notification type does not apply to your account. Use one of the types GET returns."];
            }
        }

        if (changes.GroupBy(c => (c.Channel, c.Type)).Any(g => g.Count() > 1))
        {
            errors["items"] = ["Each channel and type may appear once."];
        }

        if (errors.Count > 0)
        {
            throw ProblemException.Validation(errors);
        }

        var userId = UserId;
        var existing = await db.NotificationPreferences.Where(p => p.UserId == userId).ToListAsync(ct);
        foreach (var change in changes)
        {
            var row = existing.FirstOrDefault(p => p.Channel == change.Channel && p.Type == change.Type);
            if (row is null)
            {
                db.NotificationPreferences.Add(new NotificationPreference
                {
                    UserId = userId, Channel = change.Channel, Type = change.Type, Enabled = change.Enabled,
                });
            }
            else
            {
                row.Enabled = change.Enabled;
            }
        }

        await db.SaveChangesAsync(ct);
        return await PreferencesAsync(ct);
    }

    private Task<int> UnreadAsync(Guid userId, CancellationToken ct) =>
        db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && n.ReadAt == null, ct);

    internal static NotificationResponse ToResponse(Notification n)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(n.Data) ? "{}" : n.Data);
        var data = document.RootElement.Clone();
        var link = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("link", out var l) && l.ValueKind == JsonValueKind.String
            ? l.GetString()
            : null;
        return new NotificationResponse(n.Id, n.Type, n.Title, n.Body, link, data, n.CreatedAt, n.ReadAt);
    }
}
