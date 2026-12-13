using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using FluentAssertions;

namespace EventFlow.UnitTests.Approvals;

public class PolicyConditionTests
{
    private static readonly PolicyFacts Facts = new(
        BudgetTotal: 1_000_000m,
        BudgetLimit: 1_200_000m,
        CategoryTotals: new Dictionary<BudgetCategory, decimal> { [BudgetCategory.Venue] = 400_000m },
        ExpectedAttendance: 250,
        CategorySlug: "conference",
        DurationHours: 8m);

    private static readonly PolicyFacts NoFacts = new(null, null, null, null, null, null);

    private static PolicyCondition Parse(string json) =>
        PolicyCondition.Parse(json, out var errors) ?? throw new InvalidOperationException(string.Join("; ", errors.Keys));

    private static string One(string field, string op, string value) => $$"""{"all":[{"field":"{{field}}","op":"{{op}}","value":{{value}}}]}""";

    [Theory]
    // every op, at, below and above the fact
    [InlineData("budget.total", "eq", "1000000", true)]
    [InlineData("budget.total", "eq", "1000000.01", false)]
    [InlineData("budget.total", "ne", "1000000", false)]
    [InlineData("budget.total", "ne", "5", true)]
    [InlineData("budget.total", "gt", "1000000", false)]
    [InlineData("budget.total", "gt", "999999.99", true)]
    [InlineData("budget.total", "gte", "1000000", true)]
    [InlineData("budget.total", "gte", "1000000.01", false)]
    [InlineData("budget.total", "lt", "1000000", false)]
    [InlineData("budget.total", "lt", "1000000.01", true)]
    [InlineData("budget.total", "lte", "1000000", true)]
    [InlineData("budget.total", "lte", "999999.99", false)]
    [InlineData("budget.total", "in", "[1, 1000000]", true)]
    [InlineData("budget.total", "in", "[1, 2]", false)]
    // every field
    [InlineData("budget.limit", "eq", "1200000", true)]
    [InlineData("budget.categoryTotals.Venue", "gte", "400000", true)]
    [InlineData("budget.categoryTotals.Catering", "eq", "0", true)]
    [InlineData("event.expectedAttendance", "gt", "200", true)]
    [InlineData("event.durationHours", "lte", "8", true)]
    [InlineData("event.categorySlug", "eq", "\"conference\"", true)]
    [InlineData("event.categorySlug", "eq", "\"Conference\"", false)]
    [InlineData("event.categorySlug", "ne", "\"wedding\"", true)]
    [InlineData("event.categorySlug", "in", "[\"wedding\",\"conference\"]", true)]
    public void Each_op_and_field_compares_the_fact(string field, string op, string value, bool expected)
    {
        Parse(One(field, op, value)).Matches(Facts).Should().Be(expected);
    }

    [Theory]
    [InlineData("budget.total", "ne", "1")]
    [InlineData("budget.categoryTotals.Venue", "eq", "0")]
    [InlineData("event.expectedAttendance", "lt", "1000")]
    [InlineData("event.categorySlug", "ne", "\"x\"")]
    public void A_missing_fact_never_matches(string field, string op, string value)
    {
        Parse(One(field, op, value)).Matches(NoFacts).Should().BeFalse();
    }

    [Fact]
    public void Empty_condition_always_matches()
    {
        Parse("{}").Matches(NoFacts).Should().BeTrue();
        Parse("").Matches(Facts).Should().BeTrue();
        PolicyCondition.Always.Matches(NoFacts).Should().BeTrue();
    }

    [Fact]
    public void All_needs_every_clause_and_any_needs_one()
    {
        const string clauses = """[{"field":"budget.total","op":"gt","value":5},{"field":"event.expectedAttendance","op":"gt","value":1000}]""";

        Parse($$"""{"all":{{clauses}}}""").Matches(Facts).Should().BeFalse();
        Parse($$"""{"any":{{clauses}}}""").Matches(Facts).Should().BeTrue();
    }

    [Theory]
    [InlineData("[]", "condition")]
    [InlineData("nope", "condition")]
    [InlineData("""{"all":[],"any":[]}""", "condition")]
    [InlineData("""{"none":[]}""", "condition")]
    [InlineData("""{"all":[]}""", "condition.all")]
    [InlineData("""{"any":{}}""", "condition.any")]
    [InlineData("""{"all":[5]}""", "condition.all[0]")]
    [InlineData("""{"all":[{"field":"budget.secret","op":"eq","value":1}]}""", "condition.all[0].field")]
    [InlineData("""{"all":[{"field":"budget.categoryTotals.Fireworks","op":"eq","value":1}]}""", "condition.all[0].field")]
    [InlineData("""{"all":[{"field":"budget.total","op":"between","value":1}]}""", "condition.all[0].op")]
    [InlineData("""{"all":[{"field":"budget.total","op":"eq"}]}""", "condition.all[0].value")]
    [InlineData("""{"all":[{"field":"budget.total","op":"eq","value":"1"}]}""", "condition.all[0].value")]
    [InlineData("""{"all":[{"field":"budget.total","op":"in","value":[]}]}""", "condition.all[0].value")]
    [InlineData("""{"all":[{"field":"budget.total","op":"in","value":5}]}""", "condition.all[0].value")]
    [InlineData("""{"all":[{"field":"event.categorySlug","op":"gt","value":"a"}]}""", "condition.all[0].op")]
    [InlineData("""{"all":[{"field":"event.categorySlug","op":"eq","value":5}]}""", "condition.all[0].value")]
    [InlineData("""{"any":[{"field":"budget.total","op":"eq","value":1},{"field":"budget.total","op":"eq","value":1,"extra":1}]}""", "condition.any[1].extra")]
    public void Invalid_conditions_report_the_path(string json, string path)
    {
        PolicyCondition.Parse(json, out var errors).Should().BeNull();
        errors.Should().ContainKey(path);
    }

    [Fact]
    public void Selection_takes_the_first_active_match_by_sort_order()
    {
        var role = Guid.NewGuid();
        ApprovalPolicy Policy(string name, ApprovalAppliesTo to, string condition, int sort, bool active = true) =>
            new() { Name = name, AppliesTo = to, Condition = condition, SortOrder = sort, RequiredRoleId = role, IsActive = active };

        var highValue = Policy("High value", ApprovalAppliesTo.ManualEvent, One("budget.total", "gt", "1000000"), 10);
        var standard = Policy("Standard", ApprovalAppliesTo.ManualEvent, "{}", 100);
        var inactive = Policy("Inactive", ApprovalAppliesTo.ManualEvent, "{}", 1, active: false);
        var proposal = Policy("Proposal", ApprovalAppliesTo.Proposal, "{}", 0);
        var policies = new[] { standard, highValue, inactive, proposal };

        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.ManualEvent, Facts with { BudgetTotal = 1_000_000.01m }).Should().BeSameAs(highValue);
        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.ManualEvent, Facts).Should().BeSameAs(standard, "1,000,000 is not above the threshold");
        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.Proposal, Facts).Should().BeSameAs(proposal);
        ApprovalPolicySelector.Select([highValue], ApprovalAppliesTo.ManualEvent, Facts).Should().BeNull();
    }
}
