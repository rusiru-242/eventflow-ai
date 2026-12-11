using System.Net;
using EventFlow.Domain.Common;

namespace EventFlow.Domain.Access;

/// <summary>Table <c>refresh_tokens</c> (see docs/DATABASE_DESIGN.md).</summary>
public class RefreshToken : Entity, IHasConcurrencyToken
{
    public Guid UserId { get; set; }
    public required byte[] TokenHash { get; set; }
    public Guid FamilyId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public IPAddress? CreatedByIp { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public uint RowVersion { get; set; }
}
