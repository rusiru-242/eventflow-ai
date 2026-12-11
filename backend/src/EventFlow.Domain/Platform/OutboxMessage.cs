using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>outbox_messages</c> (see docs/DATABASE_DESIGN.md).</summary>
public class OutboxMessage : Entity
{
    public required string Type { get; set; }
    public required string Payload { get; set; }
    public DateTime OccurredAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime NextAttemptAt { get; set; }
}
