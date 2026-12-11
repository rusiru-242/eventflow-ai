namespace EventFlow.Application.Common;

/// <summary>
/// Supplies the id of the authenticated user for authorship columns and audit rows.
/// Returns <c>null</c> for system work. Phase 03 provides an implementation backed by the HTTP user.
/// </summary>
public interface ICurrentUserAccessor
{
    Guid? UserId { get; }
}
