using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Venues;
using FluentAssertions;

namespace EventFlow.UnitTests.Venues;

/// <summary>VenueAccess applies the Q8 rule with the caller's permissions and roles (no database needed for these checks).</summary>
public class VenueAccessTests
{
    private sealed class FakeUser(Guid? id, string[] roles, params string[] permissions) : ICurrentUserAccessor
    {
        public Guid? UserId => id;

        public bool HasPermission(string permission) => permissions.Contains(permission);

        public bool IsInRole(string role) => roles.Contains(role);
    }

    private static VenueAccess Access(Guid? id, string[] roles, params string[] permissions) => new(null!, new FakeUser(id, roles, permissions));

    [Fact]
    public void Venue_managers_manage_their_own_and_unassigned_venues_and_admins_all()
    {
        var me = Guid.NewGuid();
        var other = Guid.NewGuid();
        var manager = Access(me, ["VenueManager"], Permissions.Venues.Manage, Permissions.Reservations.Confirm);
        manager.CanManage(me).Should().BeTrue();
        manager.CanManage((Guid?)null).Should().BeTrue();
        manager.CanManage(other).Should().BeFalse();
        manager.CanConfirm(other).Should().BeFalse();
        manager.IsSystemAdministrator.Should().BeFalse();

        var admin = Access(Guid.NewGuid(), ["SystemAdministrator"], Permissions.Venues.Manage);
        admin.CanManage(other).Should().BeTrue();
        admin.CanConfirm(other).Should().BeTrue("a system administrator confirms anywhere");

        var organizer = Access(me, ["EventOrganizer"], Permissions.Venues.Read);
        organizer.CanManage((Guid?)null).Should().BeFalse("venues.read alone manages nothing");
        organizer.CanManage(me).Should().BeFalse();

        var anonymous = Access(null, ["SystemAdministrator"], Permissions.Venues.Manage);
        anonymous.CanManage(other).Should().BeFalse();
    }

    [Fact]
    public void Confirming_needs_reservations_confirm_with_the_same_scope()
    {
        var me = Guid.NewGuid();
        var editorOnly = Access(me, ["VenueManager"], Permissions.Venues.Manage);
        editorOnly.CanManage(me).Should().BeTrue();
        editorOnly.CanConfirm(me).Should().BeFalse();
    }
}
