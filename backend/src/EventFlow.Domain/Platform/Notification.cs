using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>notifications</c> (see docs/DATABASE_DESIGN.md).</summary>
public class Notification : Entity
{
    public Guid UserId { get; set; }
    public required string Type { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public string Data { get; set; } = "{}";
    public DateTime? ReadAt { get; set; }
}
