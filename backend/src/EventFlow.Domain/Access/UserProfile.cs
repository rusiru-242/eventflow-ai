using EventFlow.Domain.Common;

namespace EventFlow.Domain.Access;

/// <summary>Table <c>user_profiles</c> (see docs/DATABASE_DESIGN.md).</summary>
public class UserProfile : TimestampedEntity, IHasConcurrencyToken
{
    public Guid UserId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public string? AvatarUrl { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public uint RowVersion { get; set; }
}
