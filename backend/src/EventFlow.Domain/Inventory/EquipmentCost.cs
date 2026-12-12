using EventFlow.Domain.Venues;

namespace EventFlow.Domain.Inventory;

/// <summary>An equipment cost estimate: <c>dailyRate × days × quantity</c>.</summary>
public readonly record struct EquipmentCostEstimate(decimal Amount, int Days, int Quantity, decimal DailyRate);

/// <summary>
/// Equipment cost (pure; decimal only). Equipment is rented by the day: <b>days</b> are the calendar days the window
/// touches in the <i>event's</i> time zone, so any part of a day counts as a whole day (a window ending exactly at
/// local midnight does not touch the next day; the same rule as <see cref="VenuePricing.CalendarDays"/>). Phase 08
/// turns the estimate into budget lines; nothing is stored.
/// </summary>
public static class EquipmentCost
{
    public static EquipmentCostEstimate Estimate(decimal dailyRate, int quantity, DateTime fromUtc, DateTime toUtc, TimeZoneInfo eventZone)
    {
        ArgumentNullException.ThrowIfNull(eventZone);
        if (fromUtc.Kind != DateTimeKind.Utc || toUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Cost windows must be UTC.");
        }

        if (toUtc <= fromUtc)
        {
            throw new ArgumentException("The window must end after it starts.");
        }

        if (dailyRate < 0 || quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyRate), "The rate must not be negative and the quantity must be positive.");
        }

        var days = VenuePricing.CalendarDays(fromUtc, toUtc, eventZone);
        return new EquipmentCostEstimate(dailyRate * days * quantity, days, quantity, dailyRate);
    }
}
