using EventFlow.Domain.Common;

namespace EventFlow.Domain.Attendance;

/// <summary>Table <c>waitlist</c> (see docs/DATABASE_DESIGN.md).</summary>
public class WaitlistEntry : AggregateEntity
{
    public Guid EventId { get; set; }
    public Guid UserId { get; set; }
    public Guid TicketTypeId { get; set; }
    public int Position { get; set; }
    public DateTime? PromotedAt { get; set; }
}
