namespace EventFlow.Tests.Shared;

/// <summary>An allocation in a peak case: hours after the case's base instant, and a quantity.</summary>
public sealed record CaseAllocation(double FromHour, double ToHour, int Quantity);

/// <summary>
/// A peak-demand case: allocations, the queried window (hours) and the exact answer. Compiled into the unit tests
/// (the C# sweep in <c>PeakDemand</c>) and the integration tests (the SQL sweep), so both run the same cases.
/// <see cref="ConservativeSum"/> is what the conservative algorithm would answer; most cases are built so it differs.
/// </summary>
public sealed record PeakCase(string Name, double WindowFrom, double WindowTo, int Peak, int ConservativeSum, IReadOnlyList<CaseAllocation> Allocations)
{
    public override string ToString() => Name;
}

public static class PeakDemandCases
{
    public static readonly IReadOnlyList<PeakCase> All =
    [
        // The example of the phase brief: 6 + 6 never overlap each other, so with stock 10 a request of 4 fits.
        new("sequential-6-and-6", 10, 12, 6, 12, [new(9, 11, 6), new(11, 13, 6)]),
        new("touching-inside-the-window", 10, 12, 5, 10, [new(10, 11, 5), new(11, 12, 5)]),
        new("touching-the-window-edges", 10, 12, 0, 0, [new(8, 10, 5), new(12, 14, 5)]),
        new("nested-in-a-long-allocation", 10, 12, 7, 11, [new(9, 13, 3), new(10, 11, 4), new(11, 12, 4)]),
        new("staggered", 10, 12, 7, 9, [new(9, 11, 2), new(10, 12, 3), new(11, 13, 4)]),
        new("all-overlap-at-one-instant", 10, 12, 9, 9, [new(9, 13, 3), new(10, 12, 4), new(11, 13, 2)]),
        new("same-window-twice", 10, 12, 8, 8, [new(10, 12, 3), new(10, 12, 5)]),
        new("half-hour-steps", 10, 12, 4, 7, [new(10, 10.5, 4), new(10.5, 11.5, 3)]),
        new("nothing-in-the-window", 10, 12, 0, 0, []),
    ];
}
