using EventFlow.Domain.Common;

namespace EventFlow.Domain.Events;

/// <summary>Table <c>event_status_history</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EventStatusHistory : Entity, IAppendOnly
{
    public Guid EventId { get; set; }
    public EventStatus? FromStatus { get; set; }
    public EventStatus ToStatus { get; set; }
    public Guid? ChangedBy { get; set; }
    public string? Reason { get; set; }
    public DateTime ChangedAt { get; set; }
}
