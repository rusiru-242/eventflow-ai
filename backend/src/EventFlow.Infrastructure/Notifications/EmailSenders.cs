using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>
/// Development only: "sends" a notification e-mail by logging the recipient, subject and plain-text body. The text is
/// built from templates and contains no tokens, codes or secrets (ticket QR codes are never e-mailed).
/// </summary>
public sealed partial class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public bool IsConfigured => true;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        LogEmail(logger, message.To, message.Subject, message.Text);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "DEVELOPMENT e-mail to {To}: {Subject}\n{Text}")]
    private static partial void LogEmail(ILogger logger, string to, string subject, string text);
}

/// <summary>
/// Every environment except Development until a real provider is added (Phase 19): fails with a clear message, so the
/// dispatcher records it and retries the e-mail later (until its attempts run out).
/// </summary>
public sealed class NotConfiguredEmailSender : IEmailSender
{
    public const string Message =
        "E-mail delivery is not configured for this environment. Set RESEND_API_KEY and EMAIL_FROM_ADDRESS (docs/DEPLOYMENT.md).";

    public bool IsConfigured => false;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(Message);
}
