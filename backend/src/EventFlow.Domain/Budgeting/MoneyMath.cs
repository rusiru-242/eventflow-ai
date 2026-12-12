namespace EventFlow.Domain.Budgeting;

/// <summary>
/// Money arithmetic (decimal only). Rounding is to 2 decimals, <b>half away from zero</b>
/// (<see cref="MidpointRounding.AwayFromZero"/>), which is what PostgreSQL's <c>round(numeric, 2)</c> does. The
/// CHECK <c>amount = round(quantity * unit_cost, 2)</c> on <c>budget_items</c> therefore always agrees with
/// <see cref="LineAmount"/>. .NET's default (banker's rounding) would not: 0.125 → 0.12 instead of 0.13.
/// </summary>
public static class MoneyMath
{
    /// <summary>The largest amount a <c>numeric(14,2)</c> money column holds.</summary>
    public const decimal MaxAmount = 999_999_999_999.99m;

    /// <summary>The largest quantity a <c>numeric(12,2)</c> quantity column holds.</summary>
    public const decimal MaxQuantity = 9_999_999_999.99m;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>A budget line amount: <c>round(quantity × unitCost, 2)</c>, half away from zero.</summary>
    public static decimal LineAmount(decimal quantity, decimal unitCost) => Round(quantity * unitCost);

    /// <summary>True when <paramref name="value"/> has no more than two decimals (what a numeric(p,2) column keeps).</summary>
    public static bool HasAtMostTwoDecimals(decimal value) => decimal.Truncate(value * 100m) == value * 100m;

    /// <summary><paramref name="part"/> as a percentage of <paramref name="whole"/>, rounded to 2 decimals (0 when the whole is 0).</summary>
    public static decimal Percent(decimal part, decimal whole) => whole == 0 ? 0 : Round(part * 100m / whole);
}
