using System.Net;
using System.Security.Claims;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace EventFlow.IntegrationTests.Auth;

/// <summary>
/// The role → permission matrix of docs/DATABASE_DESIGN.md §7, read from the document itself, is enforced:
/// for each seeded role, a real login token is evaluated against every permission policy, and the endpoints that
/// exist in this phase answer 200 or 403 accordingly.
/// </summary>
public class PermissionMatrixTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static readonly Dictionary<string, string> DemoUserByRole = new(StringComparer.Ordinal)
    {
        ["Attendee"] = "attendee@eventflow.test",
        ["EventOrganizer"] = "organizer@eventflow.test",
        ["VenueManager"] = "venues@eventflow.test",
        ["ResourceManager"] = "resources@eventflow.test",
        ["EventApprover"] = "approver@eventflow.test",
        ["SystemAdministrator"] = "admin@eventflow.test",
    };

    /// <summary>(role, permission, granted) for every cell of the §7 matrix table.</summary>
    public static TheoryData<string, string, bool> Matrix()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var (role, permission, granted) in DesignMatrix.Read())
        {
            data.Add(role, permission, granted);
        }

        return data;
    }

    [Fact]
    public void The_design_matrix_covers_6_roles_and_all_41_permissions()
    {
        var cells = DesignMatrix.Read();
        cells.Select(c => c.Role).Distinct().Should().BeEquivalentTo(DemoUserByRole.Keys);
        cells.Select(c => c.Permission).Distinct().Should().BeEquivalentTo(Permissions.All);
        cells.Should().HaveCount(6 * 41);
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Permission_policy_matches_the_design(string role, string permission, bool granted)
    {
        var principal = await PrincipalForAsync(role);
        using var scope = fixture.Factory.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var result = await authorization.AuthorizeAsync(principal, permission);

        result.Succeeded.Should().Be(granted, $"{role} {(granted ? "has" : "does not have")} {permission} in DATABASE_DESIGN.md §7");
    }

    public static TheoryData<string, string, string> Endpoints()
    {
        // Representative endpoints for the permission groups that have endpoints in Phase 03.
        var data = new TheoryData<string, string, string>();
        foreach (var role in DemoUserByRole.Keys)
        {
            data.Add(role, "/api/v1/users?page=1&pageSize=5", Permissions.Users.Manage);
            data.Add(role, "/api/v1/roles", Permissions.Roles.Manage);
            data.Add(role, "/api/v1/permissions", Permissions.Roles.Manage);
            data.Add(role, "/api/v1/me", string.Empty);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Endpoints_answer_200_or_403_per_the_design(string role, string url, string permission)
    {
        var client = fixture.Client();
        var token = (await fixture.DemoLoginAsync(DemoUserByRole[role])).AccessToken;
        var expected = permission.Length == 0 || DesignMatrix.Read().Single(c => c.Role == role && c.Permission == permission).Granted
            ? HttpStatusCode.OK
            : HttpStatusCode.Forbidden;

        var response = await AuthApi.GetAsync(client, url, token);

        response.StatusCode.Should().Be(expected, $"{role} calling {url}");
    }

    [Fact]
    public async Task Access_token_carries_exactly_the_roles_and_permissions_of_the_database()
    {
        foreach (var (role, email) in DemoUserByRole)
        {
            var principal = await PrincipalForAsync(role);
            var expected = DesignMatrix.Read().Where(c => c.Role == role && c.Granted).Select(c => c.Permission);

            principal.FindAll(AuthClaims.Role).Select(c => c.Value).Should().Equal(role);
            principal.FindAll(AuthClaims.Permission).Select(c => c.Value).Should().BeEquivalentTo(expected, email);
        }
    }

    private async Task<ClaimsPrincipal> PrincipalForAsync(string role)
    {
        var token = (await fixture.DemoLoginAsync(DemoUserByRole[role])).AccessToken;
        var options = fixture.Factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, AccessTokenService.ValidationParameters(options));
        result.IsValid.Should().BeTrue();
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }
}

/// <summary>Parses the "Role → permission mapping" table of docs/DATABASE_DESIGN.md §7.1.</summary>
internal static class DesignMatrix
{
    private static readonly Lazy<IReadOnlyList<(string Role, string Permission, bool Granted)>> Cells = new(Parse);

    public static IReadOnlyList<(string Role, string Permission, bool Granted)> Read() => Cells.Value;

    private static IReadOnlyList<(string Role, string Permission, bool Granted)> Parse()
    {
        var lines = File.ReadAllLines(RepoPaths.File("docs", "DATABASE_DESIGN.md"));
        var header = Array.FindIndex(lines, l => l.StartsWith("| Permission | Attendee |", StringComparison.Ordinal));
        if (header < 0)
        {
            throw new InvalidOperationException("The permission matrix table was not found in DATABASE_DESIGN.md.");
        }

        var roles = Cellsof(lines[header]).Skip(1).ToArray();
        var cells = new List<(string, string, bool)>();
        foreach (var line in lines.Skip(header + 2).TakeWhile(l => l.StartsWith('|')))
        {
            var columns = Cellsof(line);
            var permission = columns[0];
            for (var i = 0; i < roles.Length; i++)
            {
                cells.Add((roles[i], permission, columns[i + 1].Contains('✔', StringComparison.Ordinal)));
            }
        }

        return cells;
    }

    private static string[] Cellsof(string line) =>
        [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];
}
