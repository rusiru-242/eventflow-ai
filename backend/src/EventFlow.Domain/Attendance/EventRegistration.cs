using EventFlow.Domain.Common;

namespace EventFlow.Domain.Attendance;

/// <summary>Table <c>event_registrations</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EventRegistration : AggregateEntity
{
    public Guid EventId { get; set; }
    public Guid UserId { get; set; }
    public Guid TicketTypeId { get; set; }
    public RegistrationStatus Status { get; set; } = RegistrationStatus.Registered;
    public DateTime RegisteredAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
