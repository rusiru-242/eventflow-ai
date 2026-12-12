using System.Text.RegularExpressions;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Venues;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record VenueFeatureLinkInput(Guid FeatureId, string? Notes);

/// <summary>
/// A venue's fields. Rates are decimal strings with up to 2 decimals in the platform currency (LKR; <see cref="Currency"/>
/// may be left out). PUT replaces every field, including the feature list.
/// </summary>
public sealed record VenueInput(
    string Name,
    string? Description,
    string AddressLine1,
    string? AddressLine2,
    string City,
    string? Region,
    string? PostalCode,
    string Country,
    int Capacity,
    string HourlyRate,
    string? DailyRate,
    string? Currency,
    string TimeZone,
    bool? IsActive,
    IReadOnlyList<VenueFeatureLinkInput>? Features)
{
    internal VenueCommand ToCommand()
    {
        Money.TryParse(HourlyRate, out var hourly); // validated
        decimal? daily = Money.TryParse(DailyRate, out var d) ? d : null;
        return new VenueCommand(Name, Description, AddressLine1, AddressLine2, City, Region, PostalCode, Country, Capacity, hourly,
            daily, Currency, TimeZone, IsActive ?? true,
            (Features ?? []).Select(f => new VenueFeatureLinkCommand(f.FeatureId, f.Notes)).ToList());
    }
}

/// <summary>The VenueManager to assign; null removes the assignment (any VenueManager may then manage the venue).</summary>
public sealed record VenueManagerRequest(Guid? ManagerId);

public sealed record VenueFeatureInput(string Code, string Name)
{
    internal VenueFeatureCommand ToCommand() => new(Code, Name);
}

/// <summary>A block of the venue's calendar, half-open <c>[from, to)</c> in UTC.</summary>
public sealed record VenueBlockInput(DateTime From, DateTime To, string Reason);

internal static partial class VenueRules
{
    public const int MaxName = 200;
    public const int MaxAddress = 200;
    public const int MaxCity = 100;
    public const int MaxRegion = 100;
    public const int MaxPostalCode = 20;
    public const int MaxDescription = 10_000;
    public const int MaxCapacity = 1_000_000;
    public const int MaxFeatures = 50;
    public const int MaxNotes = 500;
    public const int MaxFeatureCode = 50;
    public const int MaxFeatureName = 100;
    public const int MaxReason = 500;
    public const int MaxFeatureFilter = 20;

    [GeneratedRegex("^[A-Za-z]{2}$")]
    public static partial Regex Country();

    [GeneratedRegex("^[A-Z0-9_]+$")]
    public static partial Regex FeatureCode();

    /// <summary>Parses <c>features=CODE,CODE</c> into upper-case codes (400 for a bad code or too many).</summary>
    public static IReadOnlyList<string> FeatureCodes(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var codes = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count > MaxFeatureFilter || codes.Any(c => c.Length > MaxFeatureCode || !FeatureCode().IsMatch(c)))
        {
            throw Application.Common.ProblemException.Validation("features",
                $"Use up to {MaxFeatureFilter} comma-separated feature codes such as PROJECTOR,WIFI.");
        }

        return codes;
    }
}

internal sealed class VenueInputValidator : AbstractValidator<VenueInput>
{
    private const string MoneyMessage = "Use a non-negative amount with up to 2 decimals, as a string, for example \"15000.00\".";

    public VenueInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(VenueRules.MaxName);
        RuleFor(x => x.Description).MaximumLength(VenueRules.MaxDescription);
        RuleFor(x => x.AddressLine1).NotEmpty().MaximumLength(VenueRules.MaxAddress);
        RuleFor(x => x.AddressLine2).MaximumLength(VenueRules.MaxAddress);
        RuleFor(x => x.City).NotEmpty().MaximumLength(VenueRules.MaxCity);
        RuleFor(x => x.Region).MaximumLength(VenueRules.MaxRegion);
        RuleFor(x => x.PostalCode).MaximumLength(VenueRules.MaxPostalCode);
        RuleFor(x => x.Country).NotEmpty().Must(c => c is not null && VenueRules.Country().IsMatch(c.Trim()))
            .WithMessage("Use an ISO 3166-1 alpha-2 country code such as LK.");
        RuleFor(x => x.Capacity).InclusiveBetween(1, VenueRules.MaxCapacity);
        RuleFor(x => x.HourlyRate).NotEmpty().Must(r => Money.TryParse(r, out _)).WithMessage(MoneyMessage);
        RuleFor(x => x.DailyRate).Must(r => Money.TryParse(r, out _)).When(x => x.DailyRate is not null).WithMessage(MoneyMessage);
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
        RuleFor(x => x.TimeZone).NotEmpty().MaximumLength(Rules.MaxTimeZone).Must(tz => tz is not null && EventRules.IsIanaTimeZone(tz))
            .WithMessage("Use an IANA time zone such as Asia/Colombo.");
        RuleFor(x => x.Features).Must(f => f is null || f.Count <= VenueRules.MaxFeatures)
            .WithMessage($"A venue can have at most {VenueRules.MaxFeatures} features.");
        RuleForEach(x => x.Features).ChildRules(link =>
        {
            link.RuleFor(l => l.FeatureId).NotEmpty();
            link.RuleFor(l => l.Notes).MaximumLength(VenueRules.MaxNotes);
        });
    }
}

internal sealed class VenueFeatureInputValidator : AbstractValidator<VenueFeatureInput>
{
    public VenueFeatureInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(VenueRules.MaxFeatureCode)
            .Must(c => c is not null && VenueRules.FeatureCode().IsMatch(c.Trim().ToUpperInvariant()))
            .WithMessage("Use capital letters, digits and underscores, for example PROJECTOR.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(VenueRules.MaxFeatureName);
    }
}

internal sealed class VenueBlockInputValidator : AbstractValidator<VenueBlockInput>
{
    public VenueBlockInputValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(VenueRules.MaxReason);
        RuleFor(x => x.To).GreaterThan(x => x.From).WithMessage("to must be after from.");
    }
}

/// <summary>A hold on <see cref="VenueId"/> for <c>[from, to)</c> (UTC). It must cover the event's dates when the event has them.</summary>
public sealed record ReservationRequest(Guid VenueId, DateTime From, DateTime To);

public sealed record ReleaseReservationRequest(string? Reason);

public sealed record ExtendHoldRequest(DateTime HoldExpiresAt);

internal sealed class ReservationRequestValidator : AbstractValidator<ReservationRequest>
{
    public ReservationRequestValidator()
    {
        RuleFor(x => x.VenueId).NotEmpty();
        RuleFor(x => x.To).GreaterThan(x => x.From).WithMessage("to must be after from.");
    }
}

internal sealed class ExtendHoldRequestValidator : AbstractValidator<ExtendHoldRequest>
{
    public ExtendHoldRequestValidator() => RuleFor(x => x.HoldExpiresAt).NotEmpty();
}
