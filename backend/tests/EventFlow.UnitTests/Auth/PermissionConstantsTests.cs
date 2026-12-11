using System.Reflection;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Persistence.Seeding;
using FluentAssertions;

namespace EventFlow.UnitTests.Auth;

public class PermissionConstantsTests
{
    private static IEnumerable<string> ConstantValues() =>
        typeof(Permissions).GetNestedTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Constants_match_the_seeded_permission_codes_exactly()
    {
        var seeded = ReferenceData.Permissions.Select(p => p.Code).ToList();

        Permissions.All.Should().Equal(seeded);
        ConstantValues().Should().BeEquivalentTo(seeded).And.OnlyHaveUniqueItems().And.HaveCount(41);
    }

    [Fact]
    public void Every_role_in_the_seed_matrix_uses_known_codes()
    {
        ReferenceData.RolePermissions.Values.SelectMany(codes => codes).Should().OnlyContain(c => Permissions.IsKnown(c));
    }

    [Theory]
    [InlineData("events.create", true)]
    [InlineData("users.manage", true)]
    [InlineData("Events.Create", false)]
    [InlineData("events.delete", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKnown_is_exact(string? code, bool known) => Permissions.IsKnown(code).Should().Be(known);
}
