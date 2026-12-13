using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Common;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record TimeWindowInput(DateTime From, DateTime To);

public sealed record EquipmentWishInput(string CategoryOrItem, int Quantity);

/// <summary>Planning requirements (AI contract v1). <c>budgetLimit</c> is a 2-decimal string; <c>currency</c> defaults to the platform's.</summary>
public sealed record PlanningRequirementsInput(
    int ExpectedAttendance, TimeWindowInput? PreferredWindow, decimal? DurationHours, EventFormat Format,
    IReadOnlyList<string>? RequiredVenueFeatures, IReadOnlyList<EquipmentWishInput>? EquipmentWishes, string? BudgetLimit,
    string? Currency, string? Notes);

/// <summary>POST /events/{id}/planning-requests.</summary>
public sealed record PlanningRequestInput(string Objectives, PlanningRequirementsInput Requirements)
{
    public PlanningRequestCommand ToCommand()
    {
        var r = Requirements;
        decimal? limit = Money.TryParse(r.BudgetLimit, out var value) ? value : null; // validated
        return new PlanningRequestCommand(
            Objectives, r.ExpectedAttendance, r.PreferredWindow is { } w ? new TimeWindowDto(w.From, w.To) : null, r.DurationHours, r.Format,
            [.. (r.RequiredVenueFeatures ?? []).Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. (r.EquipmentWishes ?? []).Select(e => new EquipmentWish(e.CategoryOrItem.Trim(), e.Quantity))],
            limit, r.Currency, string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim());
    }
}

internal static class PlanningRules
{
    public const int MaxObjectives = 4000;
    public const int MaxNotes = 4000;
    public const int MaxAttendance = 100_000;
    public const decimal MaxDurationHours = 720m;
    public const int MaxFeatures = 20;
    public const int MaxWishes = 50;
    public const int MaxWishQuantity = 10_000;
    public const int MaxName = 200;
}

internal sealed class PlanningRequestInputValidator : AbstractValidator<PlanningRequestInput>
{
    public PlanningRequestInputValidator()
    {
        RuleFor(x => x.Objectives).NotEmpty().MaximumLength(PlanningRules.MaxObjectives);
        RuleFor(x => x.Requirements).NotNull();
        When(x => x.Requirements is not null, () =>
        {
            RuleFor(x => x.Requirements.ExpectedAttendance).InclusiveBetween(1, PlanningRules.MaxAttendance)
                .OverridePropertyName("requirements.expectedAttendance");
            RuleFor(x => x.Requirements.Format).IsInEnum().OverridePropertyName("requirements.format");
            RuleFor(x => x.Requirements.DurationHours)
                .Must(h => h is null || (h > 0 && h <= PlanningRules.MaxDurationHours && decimal.Round(h.Value, 2) == h.Value))
                .WithMessage($"durationHours must be greater than 0 and at most {PlanningRules.MaxDurationHours}, with at most 2 decimals.")
                .OverridePropertyName("requirements.durationHours");
            RuleFor(x => x.Requirements.PreferredWindow)
                .Must(w => w is null || w.To > w.From).WithMessage("preferredWindow.to must be after preferredWindow.from.")
                .Must((x, w) => w is null || x.Requirements.DurationHours is not { } h || (decimal)(w.To - w.From).TotalHours >= h)
                .WithMessage("The preferred window is shorter than durationHours.")
                .OverridePropertyName("requirements.preferredWindow");
            RuleFor(x => x.Requirements.RequiredVenueFeatures)
                .Must(f => f is null || (f.Count <= PlanningRules.MaxFeatures && f.All(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 100)))
                .WithMessage($"Up to {PlanningRules.MaxFeatures} feature names of at most 100 characters.")
                .OverridePropertyName("requirements.requiredVenueFeatures");
            RuleFor(x => x.Requirements.EquipmentWishes)
                .Must(w => w is null || w.Count <= PlanningRules.MaxWishes).WithMessage($"Up to {PlanningRules.MaxWishes} equipment wishes.")
                .OverridePropertyName("requirements.equipmentWishes");
            RuleForEach(x => x.Requirements.EquipmentWishes).ChildRules(wish =>
            {
                wish.RuleFor(w => w.CategoryOrItem).NotEmpty().MaximumLength(PlanningRules.MaxName);
                wish.RuleFor(w => w.Quantity).InclusiveBetween(1, PlanningRules.MaxWishQuantity);
            }).OverridePropertyName("requirements.equipmentWishes");
            RuleFor(x => x.Requirements.BudgetLimit)
                .Must(v => v is null || Money.TryParse(v, out _)).WithMessage(BudgetContractRules.MoneyMessage)
                .OverridePropertyName("requirements.budgetLimit");
            RuleFor(x => x.Requirements.Currency)
                .Must(c => c is null || (c.Trim().Length == 3 && c.Trim().All(char.IsAsciiLetter))).WithMessage("Use a 3-letter ISO currency code.")
                .OverridePropertyName("requirements.currency");
            RuleFor(x => x.Requirements.Notes).MaximumLength(PlanningRules.MaxNotes).OverridePropertyName("requirements.notes");
        });
    }
}

internal sealed class ExecuteProposalInputValidator : AbstractValidator<ExecuteProposalInput>
{
    public ExecuteProposalInputValidator() => RuleFor(x => x.ProposalVersion).GreaterThan(0);
}
