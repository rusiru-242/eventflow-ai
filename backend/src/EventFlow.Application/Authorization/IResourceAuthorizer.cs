using EventFlow.Application.Common;

namespace EventFlow.Application.Authorization;

/// <summary>
/// Ownership checks for "_own" permissions (used from Phase 05). Endpoint policies only check that a user holds a
/// permission; whether an "_own" permission applies to a particular record is decided here, in the backend.
/// </summary>
public interface IResourceAuthorizer
{
    /// <summary>
    /// True if the current user holds <paramref name="anyPermission"/>, or holds <paramref name="ownPermission"/>
    /// and owns the resource (<paramref name="resourceOwnerId"/> equals the current user's id).
    /// </summary>
    bool CanAccess(Guid? resourceOwnerId, string ownPermission, string? anyPermission = null);
}

/// <inheritdoc />
public sealed class ResourceAuthorizer(ICurrentUserAccessor currentUser) : IResourceAuthorizer
{
    public bool CanAccess(Guid? resourceOwnerId, string ownPermission, string? anyPermission = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownPermission);

        if (currentUser.UserId is not { } userId)
        {
            return false;
        }

        if (anyPermission is not null && currentUser.HasPermission(anyPermission))
        {
            return true;
        }

        return resourceOwnerId == userId && currentUser.HasPermission(ownPermission);
    }
}
