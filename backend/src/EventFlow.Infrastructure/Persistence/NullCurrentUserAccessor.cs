using EventFlow.Application.Common;

namespace EventFlow.Infrastructure.Persistence;

/// <summary>Phase 02 placeholder: there is no authenticated user yet, so all writes are attributed to the system.</summary>
public sealed class NullCurrentUserAccessor : ICurrentUserAccessor
{
    public Guid? UserId => null;
}
