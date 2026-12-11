using EventFlow.Domain.Common;

namespace EventFlow.Domain.Access;

/// <summary>Table <c>role_permissions</c> (see docs/DATABASE_DESIGN.md).</summary>
public class RolePermission : TimestampedEntity
{
    public Guid RoleId { get; set; }
    public Guid PermissionId { get; set; }
}
