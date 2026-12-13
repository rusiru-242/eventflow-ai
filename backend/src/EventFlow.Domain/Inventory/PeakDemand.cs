namespace EventFlow.Domain.Inventory;

/// <summary>One allocation's demand: <see cref="Quantity"/> units over the half-open window <c>[From, To)</c>.</summary>
public readonly record struct DemandInterval(DateTime From, DateTime To, int Quantity, Guid? AllocationId = null);

/// <summary>A piece of the demand profile: exactly <see cref="Quantity"/> units are in use throughout <c>[From, To)</c>.</summary>
public readonly record struct DemandSegment(DateTime From, DateTime To, int Quantity);

/// <summary>A segment where demand exceeds capacity, with the allocations that overlap it.</summary>
public sealed record ShortageSegment(DateTime From, DateTime To, int Demand, int Capacity, IReadOnlyList<Guid> AllocationIds)
{
    public int Shortfall => Demand - Capacity;
}

/// <summary>
/// The exact peak of concurrent demand (DATABASE_DESIGN.md Q14), by a sweep over the window boundaries: each
/// allocation adds its quantity at its start and removes it at its end; deltas at the same instant are applied
/// together, so an allocation that ends exactly when another starts never overlaps it (half-open windows). The peak is
/// the highest running total. The conservative alternative, the sum of every overlapping allocation, overstates
/// demand whenever overlapping allocations do not overlap each other (e.g. [9–11) and [11–13) against [10–12)).
/// The SQL in <c>EquipmentStock.PeakAsync</c> runs the same sweep in the database; both are tested on the same cases.
/// </summary>
public static class PeakDemand
{
    /// <summary>The highest number of units in use at any instant of <c>[from, to)</c>; 0 when nothing overlaps.</summary>
    public static int Peak(IEnumerable<DemandInterval> intervals, DateTime from, DateTime to)
    {
        var profile = Profile(intervals, from, to);
        return profile.Count == 0 ? 0 : profile.Max(s => s.Quantity);
    }

    /// <summary>The sum of every allocation overlapping the window: an upper bound of <see cref="Peak"/>, never used to decide.</summary>
    public static int ConservativeSum(IEnumerable<DemandInterval> intervals, DateTime from, DateTime to) =>
        intervals.Where(i => i.From < to && i.To > from).Sum(i => i.Quantity);

    /// <summary>
    /// The step function of demand inside <c>[from, to)</c>: consecutive segments with a positive quantity, in time
    /// order. Neighbouring segments with the same quantity are merged; instants with no demand are left out.
    /// </summary>
    public static IReadOnlyList<DemandSegment> Profile(IEnumerable<DemandInterval> intervals, DateTime from, DateTime to)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        if (to <= from)
        {
            throw new ArgumentException("The window must end after it starts.");
        }

        var deltas = new SortedDictionary<DateTime, int>();
        foreach (var interval in intervals)
        {
            if (interval.Quantity <= 0 || interval.To <= interval.From)
            {
                throw new ArgumentException("Allocations need a positive quantity and a non-empty window.");
            }

            var start = interval.From > from ? interval.From : from;
            var end = interval.To < to ? interval.To : to;
            if (start >= end)
            {
                continue; // outside the window, or only touching it
            }

            deltas[start] = deltas.GetValueOrDefault(start) + interval.Quantity;
            deltas[end] = deltas.GetValueOrDefault(end) - interval.Quantity;
        }

        var segments = new List<DemandSegment>();
        var level = 0;
        DateTime? previous = null;
        foreach (var (instant, delta) in deltas)
        {
            if (previous is { } segmentStart && level > 0 && instant > segmentStart)
            {
                if (segments.Count > 0 && segments[^1].To == segmentStart && segments[^1].Quantity == level)
                {
                    segments[^1] = segments[^1] with { To = instant };
                }
                else
                {
                    segments.Add(new DemandSegment(segmentStart, instant, level));
                }
            }

            level += delta;
            previous = instant;
        }

        return segments;
    }

    /// <summary>
    /// Whether <paramref name="after"/> is short somewhere by more than <paramref name="before"/> was: a new shortage, or
    /// a worse one. Segments may be cut differently on the two sides, so every boundary inside the new segment is checked.
    /// </summary>
    public static bool IsWorse(DateTime from, DateTime to, int shortfall, IReadOnlyCollection<(DateTime From, DateTime To, int Shortfall)> before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return before.SelectMany(b => new[] { b.From, b.To }).Where(p => p > from && p < to).Append(from)
            .Any(p => shortfall > before.Where(b => b.From <= p && p < b.To).Select(b => b.Shortfall).DefaultIfEmpty(0).Max());
    }

    /// <summary>
    /// The segments of <c>[from, to)</c> where demand exceeds <paramref name="capacity"/>, each with the allocations
    /// (those with an <see cref="DemandInterval.AllocationId"/>) that overlap it.
    /// </summary>
    public static IReadOnlyList<ShortageSegment> Shortages(IReadOnlyCollection<DemandInterval> intervals, int capacity, DateTime from, DateTime to)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        return Profile(intervals, from, to)
            .Where(s => s.Quantity > capacity)
            .Select(s => new ShortageSegment(s.From, s.To, s.Quantity, capacity,
                intervals.Where(i => i.From < s.To && i.To > s.From && i.AllocationId is not null)
                    .Select(i => i.AllocationId!.Value).Distinct().ToList()))
            .ToList();
    }
}
