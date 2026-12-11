namespace EventFlow.Domain.Common;

/// <summary>
/// A bounded, half-open UTC time window <c>[Start, End)</c>, stored as PostgreSQL <c>tstzrange</c>.
/// Back-to-back windows such as [10:00, 12:00) and [12:00, 14:00) do not overlap.
/// </summary>
public readonly record struct TimeWindow
{
    public TimeWindow(DateTime start, DateTime end)
    {
        if (start.Kind != DateTimeKind.Utc || end.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("TimeWindow bounds must be UTC (DateTimeKind.Utc).");
        }

        if (end <= start)
        {
            throw new ArgumentException("TimeWindow end must be after start.");
        }

        Start = start;
        End = end;
    }

    public DateTime Start { get; }

    public DateTime End { get; }

    public bool Overlaps(TimeWindow other) => Start < other.End && other.Start < End;
}
