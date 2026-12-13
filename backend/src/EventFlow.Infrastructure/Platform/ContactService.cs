using EventFlow.Application.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Admin;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EventFlow.Infrastructure.Platform;

public sealed record ContactCommand(string Name, string Email, string Subject, string Message, string? Website);

/// <summary>
/// The public contact form: stores a <c>contact_messages</c> row for staff (<c>contact_messages.manage</c>, Phase 11).
/// <c>Website</c> is a honeypot field that people never see: a filled one is a bot, so the message is dropped but the
/// answer is the same as for a stored one (the bot learns nothing). No e-mail is sent.
/// </summary>
public sealed partial class ContactService(EventFlowDbContext db, TimeProvider timeProvider, ILogger<ContactService> logger)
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

    public async Task<PagedResponse<ContactMessageResponse>> ListAsync(bool? handled, PageRequest page, CancellationToken ct)
    {
        var query = db.ContactMessages.AsNoTracking();
        if (handled is { } h)
        {
            query = query.Where(m => (m.HandledAt != null) == h);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(m => m.HandledBy).OfType<Guid>().ToList(), ct);
        return PagedResponse<ContactMessageResponse>.Create([.. rows.Select(m => ToResponse(m, names))], page, total);
    }

    /// <summary>Marks a message handled. Handling it again changes nothing.</summary>
    public async Task<ContactMessageResponse> HandleAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        var message = await db.ContactMessages.FirstOrDefaultAsync(m => m.Id == id, ct)
                      ?? throw ProblemException.NotFound("The message does not exist.");
        if (message.HandledAt is null)
        {
            message.HandledAt = timeProvider.GetUtcNow().UtcDateTime;
            message.HandledBy = actorId;
            await db.SaveChangesAsync(ct);
            await db.Entry(message).ReloadAsync(ct); // the stored time has microsecond precision
        }

        return ToResponse(message, await NamesAsync(message.HandledBy is { } by ? [by] : [], ct));
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.UserProfiles.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => (p.FirstName + " " + p.LastName).Trim(), ct);

    private static ContactMessageResponse ToResponse(ContactMessage m, IReadOnlyDictionary<Guid, string> names) =>
        new(m.Id, m.Name, m.Email, m.Subject, m.Message, m.CreatedAt, m.HandledAt, m.HandledBy,
            m.HandledBy is { } by ? names.GetValueOrDefault(by) : null);

    [LoggerMessage(Level = LogLevel.Information, Message = "Contact form submission dropped: the honeypot field was filled")]
    private static partial void LogHoneypot(ILogger logger);
}
