using System.Globalization;
using EventFlow.Domain.Budgeting;
using FluentAssertions;

namespace EventFlow.UnitTests.Budgets;

/// <summary>
/// MoneyMath must agree with PostgreSQL's <c>round(numeric, 2)</c> (half away from zero), because budget_items has
/// CHECK <c>amount = round(quantity * unit_cost, 2)</c>. The integration tests run the same cases through the database.
/// </summary>
public class MoneyMathTests
{
    /// <summary>quantity, unitCost, what PostgreSQL's round(quantity * unit_cost, 2) returns.</summary>
    public static TheoryData<string, string, string> PostgresRoundCases => new()
    {
        { "1", "0.125", "0.13" },        // a tie: banker's rounding would give 0.12
        { "1", "0.135", "0.14" },
        { "1", "0.145", "0.15" },        // banker's rounding: 0.14
        { "0.5", "0.25", "0.13" },       // 0.125
        { "0.5", "0.05", "0.03" },       // 0.025: banker's rounding gives 0.02
        { "2.5", "0.01", "0.03" },       // 0.025
        { "1.5", "0.03", "0.05" },       // 0.045
        { "0.33", "0.33", "0.11" },      // 0.1089
        { "3", "33.33", "99.99" },
        { "12.5", "1999.99", "24999.88" }, // 24999.875
        { "0.01", "0.01", "0.00" },
        { "9999999999.99", "0.01", "100000000.00" }, // 99999999.9999
    };

    [Theory]
    [MemberData(nameof(PostgresRoundCases))]
    public void LineAmount_rounds_half_away_from_zero_like_PostgreSQL(string quantity, string unitCost, string expected)
    {
        MoneyMath.LineAmount(D(quantity), D(unitCost)).Should().Be(D(expected));
    }

    [Fact]
    public void Default_decimal_rounding_would_disagree_with_the_database()
    {
        Math.Round(0.125m, 2).Should().Be(0.12m, "banker's rounding is the .NET default");
        MoneyMath.Round(0.125m).Should().Be(0.13m);
        MoneyMath.Round(-0.125m).Should().Be(-0.13m, "away from zero on both sides");
    }

    [Theory]
    [InlineData("1.00", true)]
    [InlineData("1.5", true)]
    [InlineData("1.25", true)]
    [InlineData("1.255", false)]
    [InlineData("0.001", false)]
    public void Two_decimal_check(string value, bool expected) => MoneyMath.HasAtMostTwoDecimals(D(value)).Should().Be(expected);

    [Fact]
    public void Percent_is_rounded_and_zero_for_an_empty_whole()
    {
        MoneyMath.Percent(1m, 3m).Should().Be(33.33m);
        MoneyMath.Percent(2m, 3m).Should().Be(66.67m);
        MoneyMath.Percent(5m, 0m).Should().Be(0m);
    }

    private static decimal D(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
