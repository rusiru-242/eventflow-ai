namespace EventFlow.Domain.Venues;

public enum PricingBasis
{
    Hourly,
    Daily,
}

/// <summary>A price estimate: the amount, the hours and calendar days it was computed from, and which rate won.</summary>
public readonly record struct VenuePrice(decimal Amount, int Hours, int Days, PricingBasis Basis);

/// <summary>
/// Venue pricing (pure; decimal only, never floating point).
/// <list type="bullet">
/// <item><b>H</b> = the elapsed hours of <c>[from, to)</c>, rounded up to the next full hour. Elapsed time is measured in
/// UTC, so a DST change inside the window counts the hours that actually pass.</item>
/// <item><b>D</b> = the calendar days the window touches in the venue's time zone: from the local date of
/// <c>from</c> to the local date of the last instant before <c>to</c> (a window ending exactly at local midnight does
/// not touch the next day).</item>
/// <item>Price = <c>hourlyRate × H</c>, or <c>dailyRate × D</c> when a daily rate is set and that is cheaper
/// (on a tie the hourly price is used).</item>
/// </list>
/// </summary>
public static class VenuePricing
{
    public static VenuePrice Estimate(decimal hourlyRate, decimal? dailyRate, DateTime fromUtc, DateTime toUtc, TimeZoneInfo venueZone)
    {
        ArgumentNullException.ThrowIfNull(venueZone);
        if (fromUtc.Kind != DateTimeKind.Utc || toUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Pricing windows must be UTC.");
        }

        if (toUtc <= fromUtc)
        {
            throw new ArgumentException("The window must end after it starts.");
        }

        if (hourlyRate < 0 || dailyRate < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hourlyRate), "Rates must not be negative.");
        }

        var hours = Hours(fromUtc, toUtc);
        var days = CalendarDays(fromUtc, toUtc, venueZone);
        var hourly = hourlyRate * hours;
        if (dailyRate is { } daily && daily * days < hourly)
        {
            return new VenuePrice(daily * days, hours, days, PricingBasis.Daily);
        }

        return new VenuePrice(hourly, hours, days, PricingBasis.Hourly);
    }

    /// <summary>Elapsed hours, rounded up to the next full hour (computed on ticks, so there is no float rounding).</summary>
    public static int Hours(DateTime fromUtc, DateTime toUtc)
    {
        var ticks = (toUtc - fromUtc).Ticks;
        return checked((int)((ticks + TimeSpan.TicksPerHour - 1) / TimeSpan.TicksPerHour));
    }

    /// <summary>Local calendar days touched by <c>[from, to)</c> in <paramref name="zone"/>.</summary>
    public static int CalendarDays(DateTime fromUtc, DateTime toUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var firstDay = TimeZoneInfo.ConvertTimeFromUtc(fromUtc, zone).Date;
        var lastInstant = TimeZoneInfo.ConvertTimeFromUtc(toUtc.AddTicks(-1), zone).Date;
        return (lastInstant - firstDay).Days + 1;
    }
}
