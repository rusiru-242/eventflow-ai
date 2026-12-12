using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Events;

/// <summary>
/// Loads an event and applies the ownership rule. Records the caller may not see answer <b>404</b>, exactly like
/// records that do not exist, so organizers cannot discover other organizers' events (docs/SECURITY.md).
/// The endpoint policy has already checked that the caller holds one of the permissions.
/// </summary>
public sealed class EventAccess(EventFlowDbContext db, IResourceAuthorizer authorizer, ICurrentUserAccessor currentUser)
{
    public Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    public bool Has(string permission) => currentUser.HasPermission(permission);

    public async Task<Event> ForReadAsync(Guid id, CancellationToken ct, bool track = false) =>
        await LoadAsync(id, Permissions.Events.ReadOwn, Permissions.Events.ReadAny, track, ct);

    public async Task<Event> ForUpdateAsync(Guid id, CancellationToken ct) =>
        await LoadAsync(id, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny, track: true, ct);

    /// <summary>The event if the caller holds <paramref name="anyPermission"/>, or <paramref name="ownPermission"/> and organizes it.</summary>
    public async Task<Event> LoadAsync(Guid id, string ownPermission, string? anyPermission, bool track, CancellationToken ct)
    {
        var query = track ? db.Events : db.Events.AsNoTracking();
        var ev = await query.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (ev is null || !authorizer.CanAccess(ev.OrganizerId, ownPermission, anyPermission))
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        return ev;
    }

    public void EnsureAccess(Guid organizerId, string ownPermission, string? anyPermission)
    {
        if (!authorizer.CanAccess(organizerId, ownPermission, anyPermission))
        {
            throw ProblemException.NotFound("The event does not exist.");
        }
    }
}
