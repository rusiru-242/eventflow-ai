namespace EventFlow.Application.Common;

/// <summary>
/// The authenticated user of the current request, for authorship columns, audit rows and resource checks.
/// <see cref="UserId"/> is <c>null</c> for anonymous requests and system work (seeding, background jobs).
/// </summary>
public interface ICurrentUserAccessor
{
    Guid? UserId { get; }

    /// <summary>True if the current user's access token carries the permission code.</summary>
    bool HasPermission(string permission);

    /// <summary>
    /// True if the current user's access token carries the role. Use permissions for access decisions; roles only
    /// where a rule names a role (SystemAdministrator's unscoped venue access, DATABASE_DESIGN.md Q8).
    /// </summary>
    bool IsInRole(string role);
}
