using EventFlow.Domain.Common;

namespace EventFlow.Domain.Events;

/// <summary>Table <c>event_requests</c> (see docs/DATABASE_DESIGN.md).</summary>
public class EventRequest : Entity
{
    public Guid EventId { get; set; }
    public int Version { get; set; }
    public required string Objectives { get; set; }
    public string Requirements { get; set; } = "{}";
    public TimeWindow? PreferredWindow { get; set; }
    public int ExpectedAttendance { get; set; }
    public decimal? BudgetLimit { get; set; }
    public string? Currency { get; set; }
    public Guid SubmittedBy { get; set; }
    public DateTime SubmittedAt { get; set; }
}
