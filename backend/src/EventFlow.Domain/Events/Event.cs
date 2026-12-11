using EventFlow.Domain.Common;

namespace EventFlow.Domain.Events;

/// <summary>Table <c>events</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Event : AggregateEntity, ISoftDeletable
{
    public Guid OrganizerId { get; set; }
    public Guid CategoryId { get; set; }
    public required string Title { get; set; }
    public required string Slug { get; set; }
    public string? Description { get; set; }
    public EventStatus Status { get; set; } = EventStatus.Draft;
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public int ExpectedAttendance { get; set; }
    public EventVisibility Visibility { get; set; } = EventVisibility.Private;
    public DateTime? PublishedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? DeletedAt { get; set; }
}
