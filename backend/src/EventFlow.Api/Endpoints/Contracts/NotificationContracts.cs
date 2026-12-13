using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Notifications;
using EventFlow.Infrastructure.Platform;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record NotificationPreferenceInput(NotificationChannel Channel, string Type, bool Enabled);

/// <summary>Preferences to change; the others keep their current value.</summary>
public sealed record NotificationPreferencesInput(IReadOnlyList<NotificationPreferenceInput> Items)
{
    public IReadOnlyList<NotificationPreferenceChange> ToChanges() =>
        [.. (Items ?? []).Select(i => new NotificationPreferenceChange(i.Channel, (i.Type ?? "").Trim(), i.Enabled))];
}

/// <summary>
/// The public contact form. <c>website</c> is a honeypot: the form hides it from people, so only bots fill it in.
/// </summary>
public sealed record ContactInput(string Name, string Email, string Subject, string Message, string? Website)
{
    public ContactCommand ToCommand() => new(Name, Email, Subject, Message, Website);
}

public sealed record ContactReceivedResponse(string Status);

internal static class ContactRules
{
    public const int MaxName = 200;
    public const int MaxEmail = 256;
    public const int MaxSubject = 200;
    public const int MaxMessage = 10_000;
}

internal sealed class NotificationPreferencesInputValidator : AbstractValidator<NotificationPreferencesInput>
{
    public NotificationPreferencesInputValidator()
    {
        RuleFor(x => x.Items).NotNull().Must(i => i is { Count: > 0 and <= NotificationService.MaxPreferenceChanges })
            .WithMessage($"Send between 1 and {NotificationService.MaxPreferenceChanges} preferences.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Channel).IsInEnum();
            item.RuleFor(i => i.Type).NotEmpty().MaximumLength(100);
        });
    }
}

internal sealed class ContactInputValidator : AbstractValidator<ContactInput>
{
    public ContactInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ContactRules.MaxName);
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.MaxEmail).EmailAddress();
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(ContactRules.MaxSubject);
        RuleFor(x => x.Message).NotEmpty().MaximumLength(ContactRules.MaxMessage);
        RuleFor(x => x.Website).MaximumLength(500);
    }
}
