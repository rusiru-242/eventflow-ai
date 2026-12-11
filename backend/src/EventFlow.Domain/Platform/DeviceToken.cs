using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>device_tokens</c> (see docs/DATABASE_DESIGN.md).</summary>
public class DeviceToken : Entity
{
    public Guid UserId { get; set; }
    public required string Token { get; set; }
    public DevicePlatform Platform { get; set; }
    public DateTime LastSeenAt { get; set; }
}
