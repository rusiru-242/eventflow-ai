namespace EventFlow.Domain.Inventory;

/// <summary>What happened to an allocation's equipment so far (sums of its movements).</summary>
public readonly record struct MovementTally(int CheckedOut, int Returned, int Damaged, int Lost)
{
    /// <summary>Units checked out and not yet returned, reported damaged or lost.</summary>
    public int Outstanding => CheckedOut - Returned - Damaged - Lost;

    public MovementTally With(MovementType type, int quantity) => type switch
    {
        MovementType.CheckOut => this with { CheckedOut = CheckedOut + quantity },
        MovementType.Return => this with { Returned = Returned + quantity },
        MovementType.Damaged => this with { Damaged = Damaged + quantity },
        MovementType.Lost => this with { Lost = Lost + quantity },
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>Why a movement is refused.</summary>
public enum MovementError
{
    None,
    /// <summary>A check-out would leave more units out than the allocation holds.</summary>
    ExceedsAllocation,
    /// <summary>A return, damage or loss of more units than are out.</summary>
    NotCheckedOut,
}

/// <summary>
/// Movement rules (pure). The ledger is append-only, so a movement is checked before it is written:
/// <list type="bullet">
/// <item>Outstanding units (checked out − returned − damaged − lost) stay between 0 and the allocated quantity.</item>
/// <item>A serialized unit goes Available → InUse on check-out, InUse → Available on return, InUse → Maintenance when
/// damaged and InUse → Retired when lost. Units in Maintenance or Retired cannot be checked out, and an InUse unit is
/// out on exactly one allocation, so it cannot be checked out twice.</item>
/// <item>Staff change unit status by hand only between Available and Maintenance, or to Retired; InUse is set and
/// cleared only by movements, and Retired is final.</item>
/// </list>
/// </summary>
public static class MovementRules
{
    public static MovementError Check(MovementType type, int quantity, int allocated, MovementTally tally)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantities are positive.");
        }

        return type == MovementType.CheckOut
            ? (tally.Outstanding + quantity > allocated ? MovementError.ExceedsAllocation : MovementError.None)
            : (quantity > tally.Outstanding ? MovementError.NotCheckedOut : MovementError.None);
    }

    /// <summary>The unit's status after the movement, or null when the unit is not in the status the movement needs.</summary>
    public static EquipmentUnitStatus? UnitAfter(MovementType type, EquipmentUnitStatus current) => (type, current) switch
    {
        (MovementType.CheckOut, EquipmentUnitStatus.Available) => EquipmentUnitStatus.InUse,
        (MovementType.Return, EquipmentUnitStatus.InUse) => EquipmentUnitStatus.Available,
        (MovementType.Damaged, EquipmentUnitStatus.InUse) => EquipmentUnitStatus.Maintenance,
        (MovementType.Lost, EquipmentUnitStatus.InUse) => EquipmentUnitStatus.Retired,
        _ => null,
    };

    /// <summary>
    /// Whether staff may move a unit from <paramref name="from"/> to <paramref name="to"/> by hand. Keeping the status
    /// (for example while correcting a serial number) is always allowed.
    /// </summary>
    public static bool CanChangeByHand(EquipmentUnitStatus from, EquipmentUnitStatus to) => (from, to) switch
    {
        _ when from == to => true,
        (EquipmentUnitStatus.Available, EquipmentUnitStatus.Maintenance) => true,
        (EquipmentUnitStatus.Maintenance, EquipmentUnitStatus.Available) => true,
        (EquipmentUnitStatus.Available or EquipmentUnitStatus.Maintenance, EquipmentUnitStatus.Retired) => true,
        _ => false,
    };

    /// <summary>Units that count towards capacity: available or out on an allocation (not in maintenance, not retired).</summary>
    public static bool CountsTowardsCapacity(EquipmentUnitStatus status) =>
        status is EquipmentUnitStatus.Available or EquipmentUnitStatus.InUse;
}
