using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>
/// Table <c>device_tokens</c> (see docs/DATABASE_DESIGN.md): a phone that may receive push notifications. The provider
/// token is needed to send, so it is stored while the registration is active and cleared when it is revoked. It is never
/// logged, audited or returned by the API; <see cref="TokenHash"/> finds it again.
/// </summary>
public class DeviceToken : Entity
{
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the provider token.</summary>
    public required byte[] TokenHash { get; set; }

    public string? Token { get; set; }
    public DevicePlatform Platform { get; set; }

    /// <summary>The refresh-token family that registered the device: ending that session revokes it.</summary>
    public Guid? SessionId { get; set; }

    public DateTime LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
