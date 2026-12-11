using System.Text.RegularExpressions;
using EventFlow.Infrastructure.Persistence.Seeding;
using FluentAssertions;

namespace EventFlow.UnitTests.Persistence;

/// <summary>The seeded permissions and role matrix are exactly the ones in docs/DATABASE_DESIGN.md §7.1.</summary>
public partial class ReferenceDataTests
{
    private static readonly string[] MatrixRoles =
    [
        ReferenceData.Roles.Attendee, ReferenceData.Roles.EventOrganizer, ReferenceData.Roles.VenueManager,
        ReferenceData.Roles.ResourceManager, ReferenceData.Roles.EventApprover, ReferenceData.Roles.SystemAdministrator,
    ];

    private static readonly Lazy<string[]> DesignLines = new(() => File.ReadAllLines(RepoPaths.File("docs", "DATABASE_DESIGN.md")));

    [GeneratedRegex(@"^\| (\d+) \| `([a-z_.]+)` \| ([a-z_]+) \| (.+) \|$")]
    private static partial Regex PermissionRow();

    [Fact]
    public void Permissions_match_the_design_table()
    {
        var designed = DesignLines.Value.Select(l => PermissionRow().Match(l)).Where(m => m.Success)
            .Select(m => new ReferenceData.PermissionDefinition(m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value))
            .ToList();

        designed.Should().HaveCount(41);
        ReferenceData.Permissions.Should().Equal(designed);
        ReferenceData.Permissions.Select(p => p.Code).Should().OnlyHaveUniqueItems()
            .And.OnlyContain(c => Regex.IsMatch(c, @"^[a-z_]+\.[a-z_]+$"));
    }

    [Fact]
    public void Role_matrix_matches_the_design_table()
    {
        var lines = DesignLines.Value;
        var header = Array.FindIndex(lines, l => l.StartsWith("| Permission | Attendee |", StringComparison.Ordinal));
        header.Should().BePositive("the matrix header must exist in the design doc");
        lines[header].Split('|', StringSplitOptions.TrimEntries)[2..^1].Should().Equal(MatrixRoles);

        var designed = MatrixRoles.ToDictionary(r => r, _ => new List<string>());
        foreach (var line in lines.Skip(header + 2).TakeWhile(l => l.StartsWith('|')))
        {
            var cells = line.Split('|', StringSplitOptions.TrimEntries)[1..^1];
            for (var i = 0; i < MatrixRoles.Length; i++)
            {
                if (cells[i + 1] == "✔")
                {
                    designed[MatrixRoles[i]].Add(cells[0]);
                }
            }
        }

        designed.Values.Sum(v => v.Count).Should().Be(83);
        ReferenceData.RolePermissions.Keys.Should().BeEquivalentTo(MatrixRoles);
        foreach (var role in MatrixRoles)
        {
            ReferenceData.RolePermissions[role].Should().BeEquivalentTo(designed[role], role);
        }
    }

    [Fact]
    public void Matrix_details_from_the_decisions_hold()
    {
        var all = ReferenceData.Permissions.Select(p => p.Code);

        ReferenceData.RolePermissions[ReferenceData.Roles.SystemAdministrator].Should().BeEquivalentTo(all);
        ReferenceData.RolePermissions[ReferenceData.Roles.EventOrganizer].Should().Contain(["venues.read", "equipment.read"], "decision Q9");
        ReferenceData.RolePermissions.Values.SelectMany(c => c).Should().OnlyContain(c => all.Contains(c));
        ReferenceData.RolePermissions.Values.Should().OnlyContain(codes => codes.Distinct().Count() == codes.Count);
        ReferenceData.SystemSettings[ReferenceData.DefaultCurrencyKey].Should().Be("\"LKR\"", "decision Q1");
    }

    [Fact]
    public void Approval_policies_use_the_lkr_high_value_threshold()
    {
        var highValue = ReferenceData.ApprovalPolicies.Single(p => p.Name == ReferenceData.HighValuePolicyName);

        highValue.MinApprovals.Should().Be(2);
        highValue.Condition.Should().Contain($"\"value\":{ReferenceData.HighValueThreshold:0}");
    }
}
