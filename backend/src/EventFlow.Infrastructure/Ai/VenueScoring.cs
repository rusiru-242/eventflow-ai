using EventFlow.Domain.Common;

namespace EventFlow.Infrastructure.Ai;

/// <summary>A venue that passed the hard filters, with the numbers the score needs.</summary>
public sealed record ScoringInput(
    Guid VenueId, string Name, int Capacity, decimal Price, IReadOnlySet<string> FeatureCodes);

public sealed record ScoringContext(
    int Attendees, decimal? PriceCeiling, IReadOnlySet<string> RequiredFeatures, IReadOnlySet<string> PreferredFeatures);

public sealed record ScoredVenue(ScoringInput Venue, VenueFit Fit, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing);

/// <summary>
/// The deterministic score and the way the model's opinion is folded in. Pure functions: the same input always gives
/// the same order, which tests rely on.
/// <list type="bullet">
/// <item><b>Capacity</b> (0–40): the venue should be at least as large as the crowd, ideally filled to 80% or more
/// (<c>attendees / capacity ≥ 0.8</c> earns all 40; an emptier hall earns proportionally less).</item>
/// <item><b>Price</b> (0–30): with a price ceiling, <c>30 × (1 − price / ceiling)</c>; without one,
/// <c>30 × cheapest / price</c> among the candidates.</item>
/// <item><b>Features</b> (0–30): 20 × the share of required features present, plus 10 × the share of preferred ones
/// (a group with nothing asked for earns its full points).</item>
/// </list>
/// Ties are broken by lower price, then smaller capacity, then name (ordinal, case-insensitive), then id.
/// The model can move a venue by at most <see cref="ModelWeightPercent"/> points out of 100.
/// </summary>
public static class VenueScoring
{
    public const int CapacityPoints = 40;
    public const int PricePoints = 30;
    public const int RequiredFeaturePoints = 20;
    public const int PreferredFeaturePoints = 10;

    /// <summary>The model's whole influence: its 0–5 score is scaled to 0–20 points, the deterministic total to 0–80.</summary>
    public const int ModelWeightPercent = 20;

    /// <summary>A venue the model did not mention is scored as neutral.</summary>
    public const decimal NeutralSoftFit = 2.5m;

    public const decimal MaxSoftFit = 5m;
    private const decimal IdealUtilisation = 0.8m;

    public static IReadOnlyList<ScoredVenue> Score(IReadOnlyCollection<ScoringInput> venues, ScoringContext context)
    {
        ArgumentNullException.ThrowIfNull(venues);
        ArgumentNullException.ThrowIfNull(context);
        var cheapest = venues.Count == 0 ? 0m : venues.Min(v => v.Price);
        var scored = new List<ScoredVenue>(venues.Count);
        foreach (var v in venues)
        {
            var capacity = CapacityScore(context.Attendees, v.Capacity);
            var price = PriceScore(v.Price, context.PriceCeiling, cheapest);
            var matched = context.RequiredFeatures.Concat(context.PreferredFeatures).Where(v.FeatureCodes.Contains)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var missing = context.RequiredFeatures.Concat(context.PreferredFeatures).Where(f => !v.FeatureCodes.Contains(f))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var features = FeatureScore(v.FeatureCodes, context.RequiredFeatures, context.PreferredFeatures);
            scored.Add(new ScoredVenue(v, new VenueFit(capacity, price, features, capacity + price + features), matched, missing));
        }

        return [.. Order(scored, s => s.Fit.Total, s => new VenueTieBreak(s.Venue.VenueId, s.Venue.Name, s.Venue.Capacity, s.Venue.Price))];
    }

    /// <summary>Best first: score, then the documented tie-breakers (price, capacity, name, id).</summary>
    public static IEnumerable<T> Order<T>(IEnumerable<T> items, Func<T, decimal> score, Func<T, VenueTieBreak> tie) =>
        items.OrderByDescending(score)
            .ThenBy(x => tie(x).Price)
            .ThenBy(x => tie(x).Capacity)
            .ThenBy(x => tie(x).Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => tie(x).VenueId);

    public static int CapacityScore(int attendees, int capacity)
    {
        if (capacity <= 0 || attendees <= 0)
        {
            return 0;
        }

        var utilisation = Math.Min(1m, (decimal)attendees / capacity);
        return Round(CapacityPoints * Math.Min(1m, utilisation / IdealUtilisation));
    }

    public static int PriceScore(decimal price, decimal? ceiling, decimal cheapest)
    {
        if (ceiling is { } limit)
        {
            return limit <= 0 ? 0 : Round(PricePoints * Math.Clamp(1m - (price / limit), 0m, 1m));
        }

        return price <= 0 ? PricePoints : Round(PricePoints * Math.Clamp(cheapest / price, 0m, 1m));
    }

    public static int FeatureScore(IReadOnlySet<string> has, IReadOnlySet<string> required, IReadOnlySet<string> preferred)
    {
        static decimal Share(IReadOnlySet<string> has, IReadOnlySet<string> wanted) =>
            wanted.Count == 0 ? 1m : (decimal)wanted.Count(has.Contains) / wanted.Count;
        return Round((RequiredFeaturePoints * Share(has, required)) + (PreferredFeaturePoints * Share(has, preferred)));
    }

    /// <summary>
    /// The final score (0–100, two decimals): <c>80% × deterministic + 20% × (soft fit / 5 × 100)</c>. A soft fit outside
    /// 0–5 is clamped, so a hostile or broken score still cannot move a venue by more than 20 points.
    /// </summary>
    public static decimal Final(int deterministicTotal, decimal? softFit)
    {
        var soft = Math.Clamp(softFit ?? NeutralSoftFit, 0m, MaxSoftFit);
        var model = soft / MaxSoftFit * 100m;
        var weight = ModelWeightPercent / 100m;
        return Math.Round((deterministicTotal * (1m - weight)) + (model * weight), 2, MidpointRounding.AwayFromZero);
    }

    private static int Round(decimal value) => (int)Math.Round(value, 0, MidpointRounding.AwayFromZero);
}

/// <summary>The facts that decide a tie.</summary>
public sealed record VenueTieBreak(Guid VenueId, string Name, int Capacity, decimal Price);
