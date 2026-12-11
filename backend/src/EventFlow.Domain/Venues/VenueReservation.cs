using EventFlow.Domain.Common;

namespace EventFlow.Domain.Venues;

/// <summary>Table <c>venue_reservations</c> (see docs/DATABASE_DESIGN.md).</summary>
public class VenueReservation : AggregateEntity
{
    public Guid VenueId { get; set; }
    public Guid EventId { get; set; }
    public required TimeWindow During { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.Held;
    public DateTime? HoldExpiresAt { get; set; }
    public Guid? ProposalId { get; set; }
    public decimal Price { get; set; }
    public required string Currency { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
}
