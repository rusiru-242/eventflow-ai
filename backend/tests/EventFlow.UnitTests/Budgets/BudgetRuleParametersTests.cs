using EventFlow.Domain.Budgeting;
using FluentAssertions;

namespace EventFlow.UnitTests.Budgets;

public class BudgetRuleParametersTests
{
    [Theory]
    [InlineData(BudgetRuleType.TotalWithinLimit, "{}")]
    [InlineData(BudgetRuleType.TotalWithinLimit, "")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":50}""")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Catering","maxPercent":100}""")]
    [InlineData(BudgetRuleType.ItemAmountMax, """{"maxPercentOfTotal":40.5}""")]
    [InlineData(BudgetRuleType.ContingencyMin, """{"category":"Other","minPercent":0.01}""")]
    public void Valid_parameters_parse(BudgetRuleType type, string json)
    {
        BudgetRuleParameters.Parse(type, json, out var errors).Should().NotBeNull();
        errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(BudgetRuleType.TotalWithinLimit, """{"limit":5}""", "parameters.limit")]
    [InlineData(BudgetRuleType.TotalWithinLimit, "[]", "parameters")]
    [InlineData(BudgetRuleType.TotalWithinLimit, "not json", "parameters")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"maxPercent":50}""", "parameters.category")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"venue","maxPercent":50}""", "parameters.category")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Venue"}""", "parameters.maxPercent")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":0}""", "parameters.maxPercent")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":100.01}""", "parameters.maxPercent")]
    [InlineData(BudgetRuleType.CategoryShareMax, """{"category":"Venue","maxPercent":"50"}""", "parameters.maxPercent")]
    [InlineData(BudgetRuleType.ItemAmountMax, """{"maxPercentOfTotal":12.345}""", "parameters.maxPercentOfTotal")]
    [InlineData(BudgetRuleType.ItemAmountMax, """{"maxPercent":40}""", "parameters.maxPercent")]
    [InlineData(BudgetRuleType.ContingencyMin, """{"category":"Other","minPercent":-1}""", "parameters.minPercent")]
    public void Invalid_parameters_report_the_field(BudgetRuleType type, string json, string field)
    {
        BudgetRuleParameters.Parse(type, json, out var errors).Should().BeNull();
        errors.Should().ContainKey(field);
    }

    [Fact]
    public void Canonical_json_round_trips()
    {
        var parsed = BudgetRuleParameters.Parse(BudgetRuleType.ContingencyMin, """{ "minPercent": 7.5, "category": "Other" }""", out _)!;

        var json = BudgetRuleParameters.ToJson(BudgetRuleType.ContingencyMin, parsed);

        json.Should().Be("""{"category":"Other","minPercent":7.5}""");
        BudgetRuleParameters.Parse(BudgetRuleType.ContingencyMin, json, out _).Should().Be(parsed);
    }
}
