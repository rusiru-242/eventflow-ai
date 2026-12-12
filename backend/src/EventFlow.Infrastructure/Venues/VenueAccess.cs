using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Venues;

/// <summary>
/// The one place that decides who may manage which venue (DATABASE_DESIGN.md Q8, <see cref="VenueManagementRule"/>).
/// Deleted or unknown venues answer 404. A venue the caller can see (venues.read) but not manage answers 403.
/// Confirming reservations uses the same scope with <c>reservations.confirm</c>.
/// </summary>
public sealed class VenueAccess(EventFlowDbContext db, ICurrentUserAccessor currentUser)
{
    public Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    public bool IsSystemAdministrator => currentUser.IsInRole(ReferenceData.Roles.SystemAdministrator);

    /// <summary>
    /// The manager of a venue the caller creates: a venue manager who is not a system administrator owns it; anyone
    /// else (administrators) creates it unassigned and assigns a manager with <c>PUT /venues/{id}/manager</c>.
    /// </summary>
    public Guid? ManagerForNewVenue =>
        currentUser.IsInRole(ReferenceData.Roles.VenueManager) && !IsSystemAdministrator ? UserId : null;

    public bool Has(string permission) => currentUser.HasPermission(permission);

    public bool CanManage(Venue venue) => CanManage(venue.ManagerId);

    public bool CanManage(Guid? managerId) =>
        currentUser.UserId is { } userId &&
        VenueManagementRule.CanManage(managerId, userId, IsSystemAdministrator, Has(Permissions.Venues.Manage));

    public bool CanConfirm(Guid? managerId) =>
        currentUser.UserId is { } userId &&
        VenueManagementRule.CanManage(managerId, userId, IsSystemAdministrator, Has(Permissions.Reservations.Confirm));

    /// <summary>A live venue, or 404.</summary>
    public async Task<Venue> ForReadAsync(Guid id, CancellationToken ct, bool track = false)
    {
        var query = track ? db.Venues : db.Venues.AsNoTracking();
        return await query.FirstOrDefaultAsync(v => v.Id == id, ct) ?? throw ProblemException.NotFound("The venue does not exist.");
    }

    /// <summary>A live venue the caller may manage: 404 if it does not exist, 403 if it is someone else's.</summary>
    public async Task<Venue> ForManageAsync(Guid id, CancellationToken ct, bool track = true)
    {
        var venue = await ForReadAsync(id, ct, track);
        EnsureCanManage(venue);
        return venue;
    }

    public void EnsureCanManage(Venue venue)
    {
        if (!CanManage(venue))
        {
            throw ProblemException.Forbidden("You can only manage venues assigned to you or venues without a manager.");
        }
    }

    /// <summary>The ids filter for venues the caller may manage (all venues for a SystemAdministrator).</summary>
    public IQueryable<Venue> Manageable()
    {
        if (IsSystemAdministrator)
        {
            return db.Venues;
        }

        var userId = UserId;
        return db.Venues.Where(v => v.ManagerId == null || v.ManagerId == userId);
    }
}
