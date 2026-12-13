using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Platform;

public sealed record ContactCommand(string Name, string Email, string Subject, string Message, string? Website);

/// <summary>
/// The public contact form: stores a <c>contact_messages</c> row for staff (<c>contact_messages.manage</c>, Phase 11).
/// <c>Website</c> is a honeypot field that people never see: a filled one is a bot, so the message is dropped but the
/// answer is the same as for a stored one (the bot learns nothing). No e-mail is sent.
/// </summary>
public sealed partial class ContactService(EventFlowDbContext db, ILogger<ContactService> logger)
{
    public async Task SubmitAsync(ContactCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!string.IsNullOrWhiteSpace(command.Website))
        {
            LogHoneypot(logger);
            return;
        }

        db.ContactMessages.Add(new ContactMessage
        {
            Name = command.Name.Trim(),
            Email = command.Email.Trim(),
            Subject = command.Subject.Trim(),
            Message = command.Message.Trim(),
        });
        await db.SaveChangesAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Contact form submission dropped: the honeypot field was filled")]
    private static partial void LogHoneypot(ILogger logger);
}
