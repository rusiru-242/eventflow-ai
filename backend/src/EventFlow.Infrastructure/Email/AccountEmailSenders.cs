using EventFlow.Application.Common;
using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Email;

/// <summary>
/// Development only: "sends" account e-mails by logging the link, so a developer can confirm an account or reset
/// a password locally. The link contains a single-use Identity token; it is never used outside Development.
/// </summary>
public sealed partial class LoggingAccountEmailSender(ILogger<LoggingAccountEmailSender> logger) : IAccountEmailSender
{
    public bool IsConfigured => true;

    public Task SendConfirmationLinkAsync(string email, Uri link, CancellationToken cancellationToken = default)
    {
        LogLink(logger, "e-mail confirmation", email, link);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(string email, Uri link, CancellationToken cancellationToken = default)
    {
        LogLink(logger, "password reset", email, link);
        return Task.CompletedTask;
    }

    public Task SendAlreadyRegisteredNoticeAsync(string email, CancellationToken cancellationToken = default)
    {
        LogNotice(logger, email);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "DEVELOPMENT e-mail ({Kind}) to {Email}: {Link}")]
    private static partial void LogLink(ILogger logger, string kind, string email, Uri link);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "DEVELOPMENT e-mail to {Email}: someone tried to register with this address, which already has an account")]
    private static partial void LogNotice(ILogger logger, string email);
}

/// <summary>Every environment except Development until a real provider is added (Phase 19): fails clearly.</summary>
public sealed class NotConfiguredAccountEmailSender : IAccountEmailSender
{
    public const string Message =
        "E-mail delivery is not configured for this environment. A real e-mail provider is added in Phase 19.";

    public bool IsConfigured => false;

    public Task SendConfirmationLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Message);

    public Task SendPasswordResetLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Message);

    public Task SendAlreadyRegisteredNoticeAsync(string email, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Message);
}
