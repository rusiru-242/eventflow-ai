using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>One push notification for one device. <see cref="DeviceToken"/> is a credential: never log it.</summary>
public sealed record PushMessage(string DeviceToken, Guid NotificationId, string Type, string Title, string Body, string? Link)
{
    public override string ToString() => $"PushMessage {{ NotificationId = {NotificationId}, Type = {Type} }}";
}

public enum PushResult
{
    Sent,

    /// <summary>The provider no longer knows the token (app removed): the registration is revoked.</summary>
    InvalidToken,
}

/// <summary>
/// The push provider boundary (docs/SYSTEM_ARCHITECTURE.md). Development logs; other environments have no provider until
/// FCM arrives in Phase 19, and then nothing is queued. A temporary failure is an exception: the message is retried.
/// </summary>
public interface IPushSender
{
    bool IsConfigured { get; }

    Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken);
}

public sealed partial class LoggingPushSender(ILogger<LoggingPushSender> logger) : IPushSender
{
    public bool IsConfigured => true;

    public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken)
    {
        LogPush(logger, message.NotificationId, message.Type);
        return Task.FromResult(PushResult.Sent);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Push (not delivered, development): notification {NotificationId} of type {Type}")]
    private static partial void LogPush(ILogger logger, Guid notificationId, string type);
}

public sealed class NotConfiguredPushSender : IPushSender
{
    public bool IsConfigured => false;

    public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No push provider is configured.");
}
