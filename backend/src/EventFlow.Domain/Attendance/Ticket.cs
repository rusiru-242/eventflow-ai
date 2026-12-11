using EventFlow.Domain.Common;

namespace EventFlow.Domain.Attendance;

/// <summary>Table <c>tickets</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Ticket : AggregateEntity
{
    public Guid RegistrationId { get; set; }
    public required string Code { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.Valid;
    public DateTime IssuedAt { get; set; }
}
