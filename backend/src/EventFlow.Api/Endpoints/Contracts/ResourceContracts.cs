using System.Globalization;
using System.Text.RegularExpressions;
using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Resources;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record EquipmentCategoryInput(string Name);

/// <summary>
/// An equipment item. <see cref="DailyRate"/> is a decimal string in the platform currency (LKR). <see cref="Sku"/> is
/// generated when left out on create (and kept when left out on update). <see cref="IsSerialized"/> cannot change
/// later. <see cref="InitialQuantity"/> is the starting stock of a non-serialized item and is only accepted on create:
/// afterwards stock changes through stock adjustments, and a serialized item's stock is its units.
/// </summary>
public sealed record EquipmentInput(
    Guid CategoryId,
    string Name,
    string? Sku,
    string? Description,
    string? UnitOfMeasure,
    string DailyRate,
    string? Currency,
    bool IsSerialized,
    bool? IsActive,
    int? InitialQuantity)
{
    internal EquipmentCommand ToCommand()
    {
        Money.TryParse(DailyRate, out var rate); // validated
        return new EquipmentCommand(CategoryId, Name, Sku, Description, UnitOfMeasure, rate, Currency, IsSerialized, IsActive ?? true, InitialQuantity);
    }
}

/// <summary>A new unit of a serialized item; it starts Available unless Maintenance is given.</summary>
public sealed record EquipmentUnitInput(string SerialNumber, EquipmentUnitStatus? Status);

/// <summary>A unit's serial number and status (by hand: Available ↔ Maintenance, or → Retired).</summary>
public sealed record EquipmentUnitUpdate(string SerialNumber, EquipmentUnitStatus Status);

/// <summary>Adds <see cref="Delta"/> (negative to remove) to a non-serialized item's stock.</summary>
public sealed record StockAdjustmentRequest(int Delta, string Reason);

public sealed record AllocationItemInput(Guid EquipmentId, int Quantity);

/// <summary>Holds every item for <c>[from, to)</c> (UTC), all or nothing.</summary>
public sealed record AllocationRequest(IReadOnlyList<AllocationItemInput> Items, DateTime From, DateTime To)
{
    internal IReadOnlyList<AllocationItemCommand> ToCommands() =>
        Items.Select(i => new AllocationItemCommand(i.EquipmentId, i.Quantity)).ToList();
}

public sealed record ReleaseAllocationRequest(string? Reason);

/// <summary>A movement of equipment for an allocation. Serialized items: one unit (<see cref="EquipmentUnitId"/>, quantity 1).</summary>
public sealed record MovementRequest(MovementType Type, int Quantity, Guid? EquipmentUnitId, string? Notes)
{
    internal MovementCommand ToCommand() => new(Type, Quantity, EquipmentUnitId, Notes);
}

internal static partial class ResourceRules
{
    public const int MaxCategoryName = 100;
    public const int MaxName = 200;
    public const int MaxSku = 64;
    public const int MaxDescription = 10_000;
    public const int MaxUnitOfMeasure = 20;
    public const int MaxSerialNumber = 100;
    public const int MaxQuantity = 1_000_000;
    public const int MaxReason = 500;
    public const int MaxNotes = 1000;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    public static partial Regex Sku();

    /// <summary>Parses <c>items=ID:QTY,ID:QTY</c> (400 for a bad entry, a repeated item or more than the maximum).</summary>
    public static IReadOnlyList<AllocationItemCommand> Items(string? value)
    {
        const string message = "Use items=EQUIPMENT_ID:QUANTITY,… with up to 50 different items and quantities of at least 1.";
        var entries = (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var items = new List<AllocationItemCommand>();
        foreach (var entry in entries)
        {
            var parts = entry.Split(':');
            if (parts.Length != 2 || !Guid.TryParse(parts[0], out var id)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity is < 1 or > MaxQuantity)
            {
                throw Application.Common.ProblemException.Validation("items", message);
            }

            items.Add(new AllocationItemCommand(id, quantity));
        }

        if (items.Count is 0 or > AllocationService.MaxItems || items.Select(i => i.EquipmentId).Distinct().Count() != items.Count)
        {
            throw Application.Common.ProblemException.Validation("items", message);
        }

        return items;
    }
}

internal sealed class EquipmentCategoryInputValidator : AbstractValidator<EquipmentCategoryInput>
{
    public EquipmentCategoryInputValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(ResourceRules.MaxCategoryName);
}

internal sealed class EquipmentInputValidator : AbstractValidator<EquipmentInput>
{
    public EquipmentInputValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ResourceRules.MaxName);
        RuleFor(x => x.Sku).MaximumLength(ResourceRules.MaxSku).Must(s => s is null || ResourceRules.Sku().IsMatch(s.Trim()))
            .WithMessage("Use letters, digits, '.', '_' and '-', starting with a letter or digit.");
        RuleFor(x => x.Description).MaximumLength(ResourceRules.MaxDescription);
        RuleFor(x => x.UnitOfMeasure).MaximumLength(ResourceRules.MaxUnitOfMeasure);
        RuleFor(x => x.DailyRate).NotEmpty().Must(r => Money.TryParse(r, out _))
            .WithMessage("Use a non-negative amount with up to 2 decimals, as a string, for example \"2500.00\".");
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
        RuleFor(x => x.InitialQuantity).InclusiveBetween(0, ResourceRules.MaxQuantity).When(x => x.InitialQuantity is not null);
    }
}

internal sealed class EquipmentUnitInputValidator : AbstractValidator<EquipmentUnitInput>
{
    public EquipmentUnitInputValidator() => RuleFor(x => x.SerialNumber).NotEmpty().MaximumLength(ResourceRules.MaxSerialNumber);
}

internal sealed class EquipmentUnitUpdateValidator : AbstractValidator<EquipmentUnitUpdate>
{
    public EquipmentUnitUpdateValidator() => RuleFor(x => x.SerialNumber).NotEmpty().MaximumLength(ResourceRules.MaxSerialNumber);
}

internal sealed class StockAdjustmentRequestValidator : AbstractValidator<StockAdjustmentRequest>
{
    public StockAdjustmentRequestValidator()
    {
        RuleFor(x => x.Delta).NotEqual(0).InclusiveBetween(-ResourceRules.MaxQuantity, ResourceRules.MaxQuantity);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(ResourceRules.MaxReason);
    }
}

internal sealed class AllocationRequestValidator : AbstractValidator<AllocationRequest>
{
    public AllocationRequestValidator()
    {
        RuleFor(x => x.Items).NotEmpty().Must(i => i is null || i.Count <= AllocationService.MaxItems)
            .WithMessage($"Allocate at most {AllocationService.MaxItems} items at once.")
            .Must(i => i is null || i.Select(x => x.EquipmentId).Distinct().Count() == i.Count)
            .WithMessage("List each equipment item once.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.EquipmentId).NotEmpty();
            item.RuleFor(i => i.Quantity).InclusiveBetween(1, ResourceRules.MaxQuantity);
        });
        RuleFor(x => x.To).GreaterThan(x => x.From).WithMessage("to must be after from.");
    }
}

internal sealed class MovementRequestValidator : AbstractValidator<MovementRequest>
{
    public MovementRequestValidator()
    {
        RuleFor(x => x.Quantity).InclusiveBetween(1, ResourceRules.MaxQuantity);
        RuleFor(x => x.Notes).MaximumLength(ResourceRules.MaxNotes);
    }
}
