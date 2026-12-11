using System.Net;
using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>audit_logs</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AuditLog : Entity, IAppendOnly
{
    public DateTime OccurredAt { get; set; }
    public Guid? ActorId { get; set; }
    public ActorType ActorType { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public required string EntityId { get; set; }
    public string Changes { get; set; } = "{}";
    public IPAddress? IpAddress { get; set; }
    public string? CorrelationId { get; set; }
}
