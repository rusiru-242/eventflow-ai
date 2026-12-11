using EventFlow.Domain.Common;

namespace EventFlow.Domain.Platform;

/// <summary>Table <c>notification_preferences</c> (see docs/DATABASE_DESIGN.md).</summary>
public class NotificationPreference : TimestampedEntity
{
    public Guid UserId { get; set; }
    public NotificationChannel Channel { get; set; }
    public required string Type { get; set; }
    public bool Enabled { get; set; } = true;
}
