using EventFlow.Domain.Common;

namespace EventFlow.Domain.Attendance;

/// <summary>Table <c>ticket_types</c> (see docs/DATABASE_DESIGN.md).</summary>
public class TicketType : AggregateEntity
{
    public Guid EventId { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public required string Currency { get; set; }
    public int Capacity { get; set; }
    public int Sold { get; set; }
    public DateTime? SalesStartsAt { get; set; }
    public DateTime? SalesEndsAt { get; set; }
}
