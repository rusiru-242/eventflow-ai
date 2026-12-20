using System.Threading.Channels;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Notifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Email;

/// <summary>
/// Notification e-mails (the outbox dispatcher): a failure propagates, so the dispatcher records it and retries later with its own
/// backoff and finally dead-letters the message, where the admin sees it.
/// </summary>
public sealed class ResendEmailSender(ResendClient client) : IEmailSender
{
    public bool IsConfigured => true;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) => client.SendAsync(message, cancellationToken);
}

/// <summary>
/// Account e-mails (confirmation, password reset, already-registered notice). The request that triggers one never waits for the provider:
/// the mail goes onto a bounded in-process queue and a background worker sends it with the client's retries. The link holds a single-use
/// token, so these mails are deliberately NOT written to the outbox table (tokens would be stored in the database); if every attempt
/// fails the failure is counted and logged without the link, and the person can ask again ("forgot password").
/// </summary>
public sealed class ResendAccountEmailSender(AccountEmailQueue queue, IOptions<AppLinkOptions> links) : IAccountEmailSender
{
    private const string Platform = "EventFlow AI";

    public bool IsConfigured => true;

    public Task SendConfirmationLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        Enqueue(EmailTemplates.Render(email, "Confirm your e-mail address",
            "Open the link below to confirm your e-mail address and finish creating your account. The link works once and expires. If you did not register, ignore this e-mail.",
            ToRelative(link), WebBase, Platform));

    public Task SendPasswordResetLinkAsync(string email, Uri link, CancellationToken cancellationToken = default) =>
        Enqueue(EmailTemplates.Render(email, "Reset your password",
            "Open the link below to choose a new password. The link works once and expires. If you did not ask for this, ignore this e-mail; your password has not changed.",
            ToRelative(link), WebBase, Platform));

    public Task SendAlreadyRegisteredNoticeAsync(string email, CancellationToken cancellationToken = default) =>
        Enqueue(EmailTemplates.Render(email, "You already have an account",
            "Someone tried to register with this e-mail address, which already has an account. If it was you, sign in or use \"Forgot password\". If not, you can ignore this e-mail.",
            "/login", WebBase, Platform));

    private string WebBase => links.Value.PublicWebUrl;

    private Task Enqueue(EmailMessage message)
    {
        queue.TryEnqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>The templates take app-relative paths; the link's path and query are already relative to the web app.</summary>
    private static string ToRelative(Uri link) => link.PathAndQuery;
}

public sealed class AccountEmailQueue(EmailStatus status)
{
    private readonly Channel<EmailMessage> channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public ChannelReader<EmailMessage> Reader => channel.Reader;

    public bool TryEnqueue(EmailMessage message)
    {
        if (channel.Writer.TryWrite(message))
        {
            return true;
        }

        status.RecordDropped();
        return false;
    }
}

public sealed partial class AccountEmailWorker(AccountEmailQueue queue, ResendClient client, ILogger<AccountEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await client.SendAsync(message, stoppingToken);
            }
            catch (EmailDeliveryException ex)
            {
                LogFailed(logger, ex.Message);
            }
#pragma warning disable CA1031 // The worker must survive any single failure.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogFailed(logger, ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "An account e-mail could not be delivered: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);
}
