using EventFlow.Domain.Common;

namespace EventFlow.Domain.Events;

/// <summary>Table <c>event_categories</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EventCategory : AggregateEntity
{
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public bool IsActive { get; set; } = true;
}
