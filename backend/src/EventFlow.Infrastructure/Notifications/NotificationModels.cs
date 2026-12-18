using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// The notification types users can receive (the outbox message types of Phases 05–08) and their default preferences.
/// A preference row (channel × type, or channel × <c>*</c>) overrides the default.
/// </summary>
public static class NotificationCatalog
{
    /// <summary>The wildcard type of a preference: every type of the channel.</summary>
    public const string AnyType = "*";

    /// <summary>Internal outbox type: one e-mail to one user, written by the dispatcher (never a notification type).</summary>
    public const string EmailMessageType = "notification.email";

    /// <summary>Internal outbox type: one push to one device, written by the dispatcher (never a notification type).</summary>
    public const string PushMessageType = "notification.push";

    public static IReadOnlyList<string> Types { get; } =
    [
        OutboxTypes.EventCancelled, OutboxTypes.RegistrationCancelled, OutboxTypes.RegistrationPromoted,
        OutboxTypes.ReservationHeld, OutboxTypes.ReservationConfirmed, OutboxTypes.ReservationReleased,
        OutboxTypes.ReservationExpired, OutboxTypes.ReservationCancelled,
        OutboxTypes.AllocationHeld, OutboxTypes.AllocationConfirmed, OutboxTypes.AllocationReleased, OutboxTypes.AllocationExpired,
        OutboxTypes.ApprovalRequested, OutboxTypes.ApprovalDecided, OutboxTypes.ApprovalReminder,
        OutboxTypes.EventScheduled, OutboxTypes.ResourceShortageDetected, OutboxTypes.AiProposalReady, OutboxTypes.AiProposalInvalid,
        OutboxTypes.AiVenueShortlistReady, OutboxTypes.AiResourceProposalReady, OutboxTypes.AiBudgetAdviceReady, OutboxTypes.AiRunFailed,
    ];

    /// <summary>The channels a user can turn on or off (Push reaches registered phones; delivery needs Phase 19).</summary>
    public static IReadOnlyList<NotificationChannel> Channels { get; } = [NotificationChannel.InApp, NotificationChannel.Email, NotificationChannel.Push];

    public static bool IsKnownType(string type) => Types.Contains(type, StringComparer.Ordinal);

    // Who can receive each type (OutboxRouter's recipients): any one of the permissions; none = every user (attendee types).
    private static readonly string[] Organizers = [Permissions.Events.Create, Permissions.Events.ReadOwn];
    private static readonly string[] VenueConfirmers = [Permissions.Reservations.Confirm];
    private static readonly string[] AllocationConfirmers = [Permissions.Allocations.Confirm];
    private static readonly string[] Approvers = [Permissions.Approvals.DecideAssigned, Permissions.Approvals.Override];

    public static IReadOnlyDictionary<string, string[]> Audience { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [OutboxTypes.EventCancelled] = [],
        [OutboxTypes.RegistrationCancelled] = [],
        [OutboxTypes.RegistrationPromoted] = [],
        [OutboxTypes.ReservationHeld] = VenueConfirmers,
        [OutboxTypes.ReservationConfirmed] = Organizers,
        [OutboxTypes.ReservationReleased] = Organizers,
        [OutboxTypes.ReservationExpired] = Organizers,
        [OutboxTypes.ReservationCancelled] = Organizers,
        [OutboxTypes.AllocationHeld] = AllocationConfirmers,
        [OutboxTypes.AllocationConfirmed] = Organizers,
        [OutboxTypes.AllocationReleased] = Organizers,
        [OutboxTypes.AllocationExpired] = Organizers,
        [OutboxTypes.ApprovalRequested] = Approvers,
        [OutboxTypes.ApprovalReminder] = Approvers,
        [OutboxTypes.ApprovalDecided] = Organizers,
        [OutboxTypes.EventScheduled] = Organizers,
        [OutboxTypes.ResourceShortageDetected] = [.. AllocationConfirmers, .. Organizers],
        [OutboxTypes.AiProposalReady] = [.. Organizers, .. Approvers],
        [OutboxTypes.AiProposalInvalid] = Organizers,
        [OutboxTypes.AiVenueShortlistReady] = Organizers,
        [OutboxTypes.AiResourceProposalReady] = Organizers,
        [OutboxTypes.AiBudgetAdviceReady] = Organizers,
        [OutboxTypes.AiRunFailed] = Organizers,
    };

    /// <summary>The types that apply to a user with these permissions, in catalog order (preferences show and accept only these).</summary>
    public static IReadOnlyList<string> TypesFor(Func<string, bool> hasPermission)
    {
        ArgumentNullException.ThrowIfNull(hasPermission);
        return [.. Types.Where(t => Audience[t] is var audience && (audience.Length == 0 || audience.Any(hasPermission)))];
    }

    /// <summary>Defaults: in-app and push for everything; e-mail for approvals, registrations and event cancellations.</summary>
    public static bool DefaultEnabled(NotificationChannel channel, string type) => channel switch
    {
        NotificationChannel.InApp or NotificationChannel.Push => true,
        NotificationChannel.Email => type.StartsWith("approval.", StringComparison.Ordinal)
                                     || type.StartsWith("registration.", StringComparison.Ordinal)
                                     || type == OutboxTypes.EventCancelled,
        _ => false,
    };

    /// <summary>Effective setting: the exact preference, else the channel's wildcard, else the default.</summary>
    public static bool IsEnabled(IEnumerable<NotificationPreference> preferences, NotificationChannel channel, string type)
    {
        bool? wildcard = null;
        foreach (var p in preferences)
        {
            if (p.Channel != channel)
            {
                continue;
            }

            if (p.Type == type)
            {
                return p.Enabled;
            }

            if (p.Type == AnyType)
            {
                wildcard = p.Enabled;
            }
        }

        return wildcard ?? DefaultEnabled(channel, type);
    }
}

/// <summary>An in-app notification as the API returns it. <c>link</c> is a path in the web app.</summary>
public sealed record NotificationResponse(
    Guid Id, string Type, string Title, string Body, string? Link, JsonElement Data, DateTime CreatedAt, DateTime? ReadAt);

public sealed record UnreadCountResponse(int Unread);

public sealed record MarkAllReadResponse(int Marked, int Unread);

/// <summary>One preference: <c>type</c> is a notification type or <c>*</c>; <c>isDefault</c> when no row overrides it.</summary>
public sealed record NotificationPreferenceItem(NotificationChannel Channel, string Type, bool Enabled, bool IsDefault);

public sealed record NotificationPreferencesResponse(
    IReadOnlyList<NotificationChannel> Channels, IReadOnlyList<string> Types, IReadOnlyList<NotificationPreferenceItem> Items);

public sealed record NotificationPreferenceChange(NotificationChannel Channel, string Type, bool Enabled);

/// <summary>An e-mail ready to send. <see cref="Html"/> is a complete, self-contained document.</summary>
public sealed record EmailMessage(string To, string Subject, string Text, string Html);

/// <summary>Sends notification e-mails (Development logs them; other environments have no provider until Phase 19).</summary>
public interface IEmailSender
{
    bool IsConfigured { get; }

    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Live push to connected clients (SignalR in the API). Pushing is best effort: the rows are the record.</summary>
public interface INotificationPublisher
{
    Task NotificationCreatedAsync(Guid userId, NotificationResponse notification, int unread, CancellationToken cancellationToken);

    Task UnreadCountChangedAsync(Guid userId, int unread, CancellationToken cancellationToken);
}

/// <summary>No live push (hosts without SignalR, such as the seeding command).</summary>
public sealed class NullNotificationPublisher : INotificationPublisher
{
    public Task NotificationCreatedAsync(Guid userId, NotificationResponse notification, int unread, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task UnreadCountChangedAsync(Guid userId, int unread, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Configuration section <c>Notifications</c>.</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Minimum retention of processed outbox rows: the approval reminder job reads earlier reminders from them.</summary>
    public static readonly TimeSpan MinimumOutboxRetention = TimeSpan.FromDays(7);

    /// <summary>Attempts before a message is left for an operator (dead letter: processed_at stays null).</summary>
    public int MaxAttempts { get; set; } = 8;

    /// <summary>Delay after the first failure; it doubles with each further failure up to <see cref="RetryMaxDelay"/>.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Processed outbox rows older than this are deleted by CleanupProcessedOutbox (at least 7 days).</summary>
    public TimeSpan OutboxRetention { get; set; } = TimeSpan.FromDays(30);

    public static string? Validate(NotificationOptions o) =>
        o.MaxAttempts is < 1 or > 100 ? "MaxAttempts must be between 1 and 100."
        : o.RetryBaseDelay < TimeSpan.FromSeconds(1) ? "RetryBaseDelay must be at least 1 second."
        : o.RetryMaxDelay < o.RetryBaseDelay ? "RetryMaxDelay must not be shorter than RetryBaseDelay."
        : o.OutboxRetention < MinimumOutboxRetention ? "OutboxRetention must be at least 7 days (approval reminders read earlier reminders from the outbox)."
        : null;

    /// <summary>The wait before attempt <paramref name="failures"/> + 1: base × 2^(failures − 1), capped.</summary>
    public TimeSpan Backoff(int failures)
    {
        var exponent = Math.Clamp(failures - 1, 0, 30);
        var delay = RetryBaseDelay.TotalSeconds * Math.Pow(2, exponent);
        return TimeSpan.FromSeconds(Math.Min(delay, RetryMaxDelay.TotalSeconds));
    }
}
