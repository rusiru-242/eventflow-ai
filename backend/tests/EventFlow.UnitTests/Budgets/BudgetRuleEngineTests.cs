using EventFlow.Domain.Budgeting;
using FluentAssertions;

namespace EventFlow.UnitTests.Budgets;

/// <summary>Table-driven tests for each rule type, boundaries included (at the limit, just above, empty, zero total).</summary>
public class BudgetRuleEngineTests
{
    private static BudgetRule Rule(BudgetRuleType type, string parameters, RuleSeverity severity = RuleSeverity.Warning) =>
        new() { Code = type.ToString().ToUpperInvariant(), Name = type.ToString(), RuleType = type, Parameters = parameters, Severity = severity };

    private static BudgetSnapshot Budget(decimal limit, params (BudgetCategory Category, decimal Amount)[] lines) =>
        new(limit, lines.Select((l, i) => new BudgetLine(new Guid(i + 1, 0, 0, new byte[8]), l.Category, $"line {i + 1}", l.Amount)).ToList());

    public static TheoryData<string, decimal, decimal[], bool> TotalWithinLimitCases => new()
    {
        { "empty budget", 0m, [], true },
        { "zero total, zero limit", 0m, [0m], true },
        { "below the limit", 1000m, [400m, 500m], true },
        { "exactly at the limit", 1000m, [400m, 600m], true },
        { "one cent above", 1000m, [400m, 600.01m], false },
        { "zero limit, any cost", 0m, [0.01m], false },
    };

    [Theory]
    [MemberData(nameof(TotalWithinLimitCases))]
    public void TotalWithinLimit(string scenario, decimal limit, decimal[] amounts, bool passes)
    {
        var budget = Budget(limit, amounts.Select(a => (BudgetCategory.Venue, a)).ToArray());

        var result = BudgetRuleEngine.Evaluate(Rule(BudgetRuleType.TotalWithinLimit, "{}", RuleSeverity.Blocking), budget);

        result.Passed.Should().Be(passes, scenario);
        result.Severity.Should().Be(RuleSeverity.Blocking);
        result.Details.Should().ContainKeys("total", "limit");
    }

    public static TheoryData<string, decimal, decimal, bool> CategoryShareMaxCases => new()
    {
        // scenario, venue amount, other amount, passes (Venue at most 50%)
        { "empty budget", 0m, 0m, true },
        { "only other costs", 0m, 100m, true },
        { "below", 49.99m, 50.01m, true },
        { "exactly 50%", 50m, 50m, true },
        { "just above 50%", 50.01m, 49.99m, false },
        { "venue only", 100m, 0m, false },
        { "1/3 is 33.33…%", 1m, 2m, true },
    };

    [Theory]
    [MemberData(nameof(CategoryShareMaxCases))]
    public void CategoryShareMax(string scenario, decimal venue, decimal other, bool passes)
    {
        var budget = Budget(1_000_000m, (BudgetCategory.Venue, venue), (BudgetCategory.Catering, other));

        var result = BudgetRuleEngine.Evaluate(Rule(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":50}"""), budget);

        result.Passed.Should().Be(passes, scenario);
        result.Details["category"].Should().Be("Venue");
    }

    public static TheoryData<string, decimal[], bool> ItemAmountMaxCases => new()
    {
        // scenario, line amounts, passes (no line above 40% of the total)
        { "empty budget", [], true },
        { "zero total", [0m, 0m], true },
        { "even split of three", [100m, 100m, 100m], true },
        { "exactly 40%", [40m, 30m, 30m], true },
        { "just above 40%", [40.01m, 30m, 29.99m], false },
        { "a single line is 100%", [10m], false },
    };

    [Theory]
    [MemberData(nameof(ItemAmountMaxCases))]
    public void ItemAmountMax(string scenario, decimal[] amounts, bool passes)
    {
        var budget = Budget(1_000_000m, amounts.Select(a => (BudgetCategory.Equipment, a)).ToArray());

        var result = BudgetRuleEngine.Evaluate(Rule(BudgetRuleType.ItemAmountMax, """{"maxPercentOfTotal":40}"""), budget);

        result.Passed.Should().Be(passes, scenario);
        if (!passes)
        {
            result.Details["itemIds"].Should().NotBeEmpty();
        }
    }

    public static TheoryData<string, decimal, decimal, bool> ContingencyMinCases => new()
    {
        // scenario, other (contingency) amount, remaining amount, passes (Other at least 5%)
        { "empty budget", 0m, 0m, true },
        { "no contingency", 0m, 100m, false },
        { "just below 5%", 4.99m, 95.01m, false },
        { "exactly 5%", 5m, 95m, true },
        { "above", 10m, 90m, true },
        { "contingency only", 100m, 0m, true },
    };

    [Theory]
    [MemberData(nameof(ContingencyMinCases))]
    public void ContingencyMin(string scenario, decimal contingency, decimal rest, bool passes)
    {
        var budget = Budget(1_000_000m, (BudgetCategory.Other, contingency), (BudgetCategory.Venue, rest));

        var result = BudgetRuleEngine.Evaluate(Rule(BudgetRuleType.ContingencyMin, """{"category":"Other","minPercent":5}"""), budget);

        result.Passed.Should().Be(passes, scenario);
    }

    [Fact]
    public void Evaluate_skips_inactive_rules_orders_by_code_and_separates_blocking_from_warnings()
    {
        var rules = new[]
        {
            Rule(BudgetRuleType.TotalWithinLimit, "{}", RuleSeverity.Blocking),
            Rule(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":50}"""),
            new BudgetRule { Code = "OFF", Name = "Off", RuleType = BudgetRuleType.TotalWithinLimit, Severity = RuleSeverity.Blocking, IsActive = false },
        };
        var budget = Budget(100m, (BudgetCategory.Venue, 150m));

        var evaluation = BudgetRuleEngine.Evaluate(rules, budget);

        evaluation.Results.Select(r => r.RuleCode).Should().Equal("CATEGORYSHAREMAX", "TOTALWITHINLIMIT");
        evaluation.HasBlockingFailures.Should().BeTrue();
        evaluation.BlockingFailures.Should().ContainSingle(r => r.RuleCode == "TOTALWITHINLIMIT");
        evaluation.Warnings.Should().ContainSingle(r => r.RuleCode == "CATEGORYSHAREMAX");
    }

    [Fact]
    public void Evaluation_is_deterministic()
    {
        var budget = Budget(100m, (BudgetCategory.Venue, 60m), (BudgetCategory.Other, 1m));
        var rules = new[] { Rule(BudgetRuleType.ItemAmountMax, """{"maxPercentOfTotal":40}""") };

        BudgetRuleEngine.Evaluate(rules, budget).Results.Should().BeEquivalentTo(BudgetRuleEngine.Evaluate(rules, budget).Results);
    }
}
