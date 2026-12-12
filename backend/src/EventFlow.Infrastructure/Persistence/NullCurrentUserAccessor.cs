using EventFlow.Application.Common;

namespace EventFlow.Infrastructure.Persistence;

/// <summary>Used outside HTTP requests (seeding, design-time tools): all writes are attributed to the system.</summary>
public sealed class NullCurrentUserAccessor : ICurrentUserAccessor
{
    public Guid? UserId => null;

    public bool HasPermission(string permission) => false;

    public bool IsInRole(string role) => false;
}
