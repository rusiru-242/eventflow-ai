using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

/// <summary>An event's editable fields. PUT replaces all of them; which ones may change depends on the status.</summary>
public sealed record EventInput(
    string Title,
    string? Description,
    Guid CategoryId,
    string? TimeZone,
    int? ExpectedAttendance,
    EventVisibility? Visibility,
    DateTime? StartsAt,
    DateTime? EndsAt)
{
    internal CreateEventCommand ToCreate() => new(Title, Description, CategoryId, TimeZone ?? "UTC", ExpectedAttendance ?? 0,
        Visibility ?? EventVisibility.Private, StartsAt, EndsAt);

    internal UpdateEventCommand ToUpdate() => new(Title, Description, CategoryId, TimeZone ?? "UTC", ExpectedAttendance ?? 0,
        Visibility ?? EventVisibility.Private, StartsAt, EndsAt);
}

public sealed record TransitionRequest(EventStatus To, string? Reason);

/// <summary>A ticket type. <see cref="Price"/> is a decimal string with up to 2 decimals; the currency defaults to the platform's.</summary>
public sealed record TicketTypeInput(
    string Name, string Price, string? Currency, int Capacity, DateTime? SalesStartsAt, DateTime? SalesEndsAt);

public sealed record EventCategoryInput(string Name, string? Slug, bool? IsActive)
{
    internal EventCategoryCommand ToCommand() => new(Name, Slug, IsActive ?? true);
}

public sealed record RegistrationRequest(Guid TicketTypeId);

public sealed record WaitlistRequest(Guid TicketTypeId);

public sealed record CheckInRequest(Guid EventId, string Payload, string? DeviceInfo);

internal static class EventRules
{
    public const int MaxTitle = 200;
    public const int MaxDescription = 10_000;
    public const int MaxReason = 1_000;
    public const int MaxAttendance = 1_000_000;
    public const int MaxCapacity = 1_000_000;
    public const int MaxTicketTypeName = 100;
    public const int MaxCategoryName = 100;
    public const int MaxPayload = 128;
    public const int MaxDeviceInfo = 256;

    /// <summary>An IANA zone id (Asia/Colombo, UTC). Windows ids such as "Sri Lanka Standard Time" are refused.</summary>
    public static bool IsIanaTimeZone(string id) =>
        Rules.IsTimeZone(id) && (TimeZoneInfo.TryConvertIanaIdToWindowsId(id.Trim(), out _) || id.Trim() == "UTC");
}

internal sealed class EventInputValidator : AbstractValidator<EventInput>
{
    public EventInputValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(EventRules.MaxTitle);
        RuleFor(x => x.Description).MaximumLength(EventRules.MaxDescription);
        RuleFor(x => x.CategoryId).NotEmpty();
        RuleFor(x => x.TimeZone).Must(tz => tz is null || EventRules.IsIanaTimeZone(tz)).MaximumLength(Rules.MaxTimeZone)
            .WithMessage("Use an IANA time zone such as Asia/Colombo.");
        RuleFor(x => x.ExpectedAttendance).InclusiveBetween(0, EventRules.MaxAttendance);
        RuleFor(x => x.Visibility).IsInEnum();
        RuleFor(x => x.EndsAt).NotNull().When(x => x.StartsAt is not null).WithMessage("Give both startsAt and endsAt, or neither.");
        RuleFor(x => x.StartsAt).NotNull().When(x => x.EndsAt is not null).WithMessage("Give both startsAt and endsAt, or neither.");
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt).When(x => x.StartsAt is not null && x.EndsAt is not null)
            .WithMessage("endsAt must be after startsAt.");
    }
}

internal sealed class TransitionRequestValidator : AbstractValidator<TransitionRequest>
{
    public TransitionRequestValidator()
    {
        RuleFor(x => x.To).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(EventRules.MaxReason);
    }
}

internal sealed class TicketTypeInputValidator : AbstractValidator<TicketTypeInput>
{
    public TicketTypeInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(EventRules.MaxTicketTypeName);
        RuleFor(x => x.Price).NotEmpty().Must(p => Money.TryParse(p, out _))
            .WithMessage("Use a non-negative amount with up to 2 decimals, as a string, for example \"1500.00\".");
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
        RuleFor(x => x.Capacity).InclusiveBetween(1, EventRules.MaxCapacity);
        RuleFor(x => x.SalesEndsAt).GreaterThan(x => x.SalesStartsAt)
            .When(x => x.SalesStartsAt is not null && x.SalesEndsAt is not null)
            .WithMessage("salesEndsAt must be after salesStartsAt.");
    }
}

internal sealed class EventCategoryInputValidator : AbstractValidator<EventCategoryInput>
{
    public EventCategoryInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(EventRules.MaxCategoryName);
        RuleFor(x => x.Slug).MaximumLength(100).Must(s => s is null || SlugGenerator.IsValid(s))
            .WithMessage("Use lowercase letters, digits and single hyphens.");
    }
}

internal sealed class RegistrationRequestValidator : AbstractValidator<RegistrationRequest>
{
    public RegistrationRequestValidator() => RuleFor(x => x.TicketTypeId).NotEmpty();
}

internal sealed class WaitlistRequestValidator : AbstractValidator<WaitlistRequest>
{
    public WaitlistRequestValidator() => RuleFor(x => x.TicketTypeId).NotEmpty();
}

internal sealed class CheckInRequestValidator : AbstractValidator<CheckInRequest>
{
    public CheckInRequestValidator()
    {
        RuleFor(x => x.EventId).NotEmpty();
        RuleFor(x => x.Payload).NotEmpty().MaximumLength(EventRules.MaxPayload);
        RuleFor(x => x.DeviceInfo).MaximumLength(EventRules.MaxDeviceInfo);
    }
}
