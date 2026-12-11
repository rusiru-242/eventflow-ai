namespace EventFlow.Application.Common;

/// <summary>
/// Sends account e-mails (confirmation, password reset). Development logs the link; other environments fail
/// clearly until a real provider is configured (Phase 19). Implementations never receive passwords.
/// </summary>
public interface IAccountEmailSender
{
    /// <summary>False when no delivery is configured; registration is then refused before any user is created.</summary>
    bool IsConfigured { get; }

    Task SendConfirmationLinkAsync(string email, Uri link, CancellationToken cancellationToken = default);

    Task SendPasswordResetLinkAsync(string email, Uri link, CancellationToken cancellationToken = default);

    /// <summary>Sent when someone registers with an e-mail address that already has an account.</summary>
    Task SendAlreadyRegisteredNoticeAsync(string email, CancellationToken cancellationToken = default);
}
