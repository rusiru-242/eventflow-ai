using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>idempotency_keys</c> (see docs/DATABASE_DESIGN.md).</summary>
public class IdempotencyKey : TimestampedEntity
{
    public required string Key { get; set; }
    public Guid UserId { get; set; }
    public required string Endpoint { get; set; }
    public required byte[] RequestHash { get; set; }
    public int? ResponseStatus { get; set; }
    public string? ResponseBody { get; set; }
    public DateTime ExpiresAt { get; set; }
}
