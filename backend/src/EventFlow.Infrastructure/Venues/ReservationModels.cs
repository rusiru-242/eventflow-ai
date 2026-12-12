using EventFlow.Domain.Common;

namespace EventFlow.Infrastructure.Venues;

/// <summary>Reservation settings, from <c>Venues:*</c>.</summary>
public sealed class VenueOptions
{
    public const string SectionName = "Venues";

    /// <summary>How long a new hold lasts before it expires (default 72 hours).</summary>
    public TimeSpan HoldDuration { get; set; } = TimeSpan.FromHours(72);

    /// <summary>The latest a hold can be extended to, counted from when it was created (default 14 days).</summary>
    public TimeSpan MaxHoldDuration { get; set; } = TimeSpan.FromDays(14);

    public static string? Validate(VenueOptions o) =>
        o.HoldDuration < TimeSpan.FromMinutes(1) ? "Venues:HoldDuration must be at least 1 minute."
        : o.MaxHoldDuration < o.HoldDuration ? "Venues:MaxHoldDuration must not be shorter than Venues:HoldDuration."
        : null;
}

/// <summary>A venue reservation. Price is a 2-decimal string in <see cref="Currency"/>.</summary>
public sealed record ReservationResponse(
    Guid Id, Guid EventId, Guid VenueId, string VenueName, DateTime From, DateTime To, BookingStatus Status,
    DateTime? HoldExpiresAt, string Price, string Currency, DateTime? ConfirmedAt, Guid? ConfirmedBy,
    DateTime CreatedAt, DateTime UpdatedAt);

/// <summary>A reservation in the managers' calendar, with the event and its organizer.</summary>
public sealed record ReservationCalendarItem(
    Guid Id, Guid VenueId, string VenueName, Guid EventId, string EventTitle, Guid OrganizerId, string? OrganizerName,
    DateTime From, DateTime To, BookingStatus Status, DateTime? HoldExpiresAt, string Price, string Currency, DateTime? ConfirmedAt);

public sealed record ReservationListQuery(Guid? VenueId, DateTime? From, DateTime? To, BookingStatus? Status);
