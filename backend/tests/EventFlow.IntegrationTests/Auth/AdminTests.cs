using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>User, role and permission administration, including the administrator safety rules.</summary>
public class AdminTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly HttpClient _client = fixture.Client();

    private Task<Guid> IdOfAsync(string email) => fixture.Database.ScalarAsync<Guid>(
        $"SELECT id FROM users WHERE normalized_email = '{email.ToUpperInvariant()}'");

    private Task<Guid> RoleIdAsync(string role) => fixture.Database.ScalarAsync<Guid>(
        $"SELECT id FROM roles WHERE name = '{role}'");

    private async Task<string> AdminTokenAsync() =>
        (await AuthApi.LoginAsync(_client, "admin@eventflow.test", fixture.DemoPassword)).AccessToken;

    private static async Task<string?> ProblemTitleAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Title;

    // 9 ------------------------------------------------------------------------------------------------------------
    [Fact]
    public async Task An_administrator_cannot_remove_their_own_admin_role_or_lock_themselves()
    {
        var token = await AdminTokenAsync();
        var adminId = await IdOfAsync("admin@eventflow.test");

        var demote = await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{adminId}/roles",
            new { roles = new[] { "Attendee" } }, token);
        demote.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemTitleAsync(demote)).Should().Contain("your own SystemAdministrator role");

        var lockSelf = await AuthApi.PostAsync(_client, $"/api/v1/users/{adminId}/lock", accessToken: token);
        lockSelf.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemTitleAsync(lockSelf)).Should().Contain("cannot lock yourself");

        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = '{adminId}' AND r.name = 'SystemAdministrator'"))
            .Should().Be(1);
    }

    [Fact]
    public async Task The_last_active_administrator_can_be_neither_demoted_nor_locked()
    {
        var adminToken = await AdminTokenAsync();
        var adminId = await IdOfAsync("admin@eventflow.test");

        // A user manager who is not an administrator: a fresh user with a custom grant of users.manage.
        var (email, password) = await fixture.CreateConfirmedUserAsync(_client, "usermanager");
        var managerId = await IdOfAsync(email);
        var approverRole = await RoleIdAsync("ResourceManager");
        var current = await (await AuthApi.GetAsync(_client, $"/api/v1/roles/{approverRole}/permissions", adminToken))
            .Content.ReadFromJsonAsync<RolePermissionsBody>(AuthApi.Json);
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{approverRole}/permissions",
            new { permissions = current!.Permissions.Append("users.manage").ToArray(), reason = "test change" }, adminToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{managerId}/roles",
            new { roles = new[] { "Attendee", "ResourceManager" } }, adminToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var managerToken = (await AuthApi.LoginAsync(_client, email, password)).AccessToken;

        var demote = await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{adminId}/roles",
            new { roles = new[] { "Attendee" } }, managerToken);
        demote.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemTitleAsync(demote)).Should().Contain("without an active administrator");

        var lockAdmin = await AuthApi.PostAsync(_client, $"/api/v1/users/{adminId}/lock", accessToken: managerToken);
        lockAdmin.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // With a second administrator, the first one may be demoted.
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{managerId}/roles",
            new { roles = new[] { "SystemAdministrator" } }, adminToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var secondAdminToken = (await AuthApi.LoginAsync(_client, email, password)).AccessToken;
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{adminId}/roles",
            new { roles = new[] { "Attendee" } }, secondAdminToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // ...but now the second one is the last.
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{managerId}/roles",
            new { roles = new[] { "Attendee" } }, secondAdminToken)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Restore the demo administrator for other tests in this class.
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{adminId}/roles",
            new { roles = new[] { "SystemAdministrator" } }, secondAdminToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task SystemAdministrator_keeps_the_permissions_needed_to_administer()
    {
        var token = await AdminTokenAsync();
        var adminRole = await RoleIdAsync("SystemAdministrator");

        var response = await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{adminRole}/permissions",
            new { permissions = new[] { "audit.read" }, reason = "test change" }, token);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM role_permissions WHERE role_id = '{adminRole}'"))
            .Should().Be(41);
    }

    [Fact]
    public async Task Role_permission_changes_are_validated_applied_and_audited()
    {
        var token = await AdminTokenAsync();
        var attendee = await RoleIdAsync("Attendee");

        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{attendee}/permissions",
            new { permissions = new[] { "no.such_permission" }, reason = "test change" }, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{Guid.NewGuid()}/permissions",
            new { permissions = Array.Empty<string>(), reason = "test change" }, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{attendee}/permissions",
            new { permissions = new[] { "registrations.create", "registrations.manage_own", "venues.read" }, reason = "test change" }, token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var body = await (await AuthApi.GetAsync(_client, $"/api/v1/roles/{attendee}/permissions", token))
            .Content.ReadFromJsonAsync<RolePermissionsBody>(AuthApi.Json);
        body!.Permissions.Should().Equal("registrations.create", "registrations.manage_own", "venues.read");

        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/roles/{attendee}/permissions",
            new { permissions = new[] { "registrations.create", "registrations.manage_own" }, reason = "test change" }, token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'role.permissions_changed' AND entity_id = '{attendee}'")).Should().Be(2);
    }

    [Fact]
    public async Task Users_can_be_listed_searched_and_read_and_roles_validated()
    {
        var token = await AdminTokenAsync();

        var page = await (await AuthApi.GetAsync(_client, "/api/v1/users?page=1&pageSize=2", token))
            .Content.ReadFromJsonAsync<UserPageBody>(AuthApi.Json);
        page!.Items.Should().HaveCount(2);
        page.TotalCount.Should().BeGreaterThanOrEqualTo(9);

        var search = await (await AuthApi.GetAsync(_client, "/api/v1/users?search=approver", token))
            .Content.ReadFromJsonAsync<UserPageBody>(AuthApi.Json);
        search!.Items.Select(u => u.Email).Should().BeEquivalentTo("approver@eventflow.test", "approver2@eventflow.test");
        search.Items.Should().OnlyContain(u => u.Roles.SequenceEqual(new[] { "EventApprover" }));

        (await AuthApi.GetAsync(_client, "/api/v1/users?pageSize=500", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(_client, $"/api/v1/users/{Guid.NewGuid()}", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var attendeeId = await IdOfAsync("attendee3@eventflow.test");
        (await AuthApi.SendAsync(_client, HttpMethod.Put, $"/api/v1/users/{attendeeId}/roles",
            new { roles = new[] { "Wizard" } }, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var roles = await (await AuthApi.GetAsync(_client, "/api/v1/roles", token))
            .Content.ReadFromJsonAsync<List<RoleBody>>(AuthApi.Json);
        roles.Should().HaveCount(6).And.OnlyContain(r => r.IsSystem);
        (await (await AuthApi.GetAsync(_client, "/api/v1/permissions", token))
            .Content.ReadFromJsonAsync<List<PermissionBody>>(AuthApi.Json)).Should().HaveCount(41);
    }

    private sealed record RolePermissionsBody(Guid RoleId, string RoleName, List<string> Permissions);

    private sealed record UserBody(Guid Id, string Email, List<string> Roles, bool IsLockedOut);

    private sealed record UserPageBody(List<UserBody> Items, int Page, int PageSize, int TotalCount);

    private sealed record RoleBody(Guid Id, string Name, bool IsSystem, int PermissionCount, int UserCount);

    private sealed record PermissionBody(string Code, string Module, string Description);
}
