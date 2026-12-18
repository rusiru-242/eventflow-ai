using System.Globalization;
using System.Text.RegularExpressions;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Ai;

/// <summary>A catalog item as the backend reads it now: facts, capacity and the exact peak demand of the window.</summary>
public sealed record CatalogItem(
    Guid Id, string Name, string Sku, string Category, string? Description, bool IsSerialized, bool IsActive, string Currency,
    decimal DailyRate, int Capacity, int PeakDemand, int HeldByEvent)
{
    /// <summary>What is left at the peak (the exact sweep of Phase 07), never below 0.</summary>
    public int Available => Math.Max(0, Capacity - PeakDemand);
}

/// <summary>Prices a quantity for the window: the same <c>dailyRate × days × quantity</c> the allocation uses.</summary>
public delegate (decimal Amount, int Days) ResourcePricing(decimal dailyRate, int quantity);

/// <summary>
/// The deterministic part of the equipment list: need lines, matching, baseline quantities, the band a model must stay in,
/// and the rule-based choice. Pure (no database, no clock), so every rule is unit-tested.
/// </summary>
public static partial class ResourceRules
{
    public const int MaxLabel = 80;
    public const int MaxNotes = 200;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "for", "of", "the", "with", "to", "equipment", "system", "systems", "set", "kit",
    };

    // ---- Need lines ------------------------------------------------------------------------------------------

    /// <summary>One need as it was written, before it is normalised.</summary>
    public sealed record RawNeed(string Label, int? Quantity, string Source, string? Notes);

    /// <summary>
    /// Normalises needs: trims and bounds the label, drops empty ones, merges the same need written twice (the first
    /// source wins; the quantity is the first stated one, or else the largest), keeps at most <paramref name="max"/>.
    /// Order is the order given, so the organizer's own needs, then the plan's, then the request's.
    /// </summary>
    public static IReadOnlyList<ResourceNeed> Normalise(IEnumerable<RawNeed> raw, int max, int maxQuantity)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var merged = new List<ResourceNeed>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var need in raw)
        {
            var label = Collapse(need.Label);
            var key = Key(label);
            if (key.Length == 0)
            {
                continue;
            }

            label = label.Length <= MaxLabel ? label : label[..MaxLabel].TrimEnd();
            var quantity = need.Quantity is { } q and >= 1 ? Math.Min(q, maxQuantity) : (int?)null;
            var notes = string.IsNullOrWhiteSpace(need.Notes) ? null : Cut(Collapse(need.Notes), MaxNotes);
            if (index.TryGetValue(key, out var at))
            {
                var first = merged[at];
                merged[at] = first with { RequestedQuantity = first.RequestedQuantity ?? quantity, Notes = first.Notes ?? notes };
                continue;
            }

            if (merged.Count >= max)
            {
                continue;
            }

            index[key] = merged.Count;
            merged.Add(new ResourceNeed(key, label, quantity, need.Source, notes));
        }

        return merged;
    }

    /// <summary>A stable key: the label's words, singular, joined with <c>-</c> (so "Chairs" and "chair" are one need).</summary>
    public static string Key(string label) => string.Join('-', Tokens(label));

    public static IReadOnlyList<string> Tokens(string text)
    {
        var words = Words().Matches((text ?? "").ToLowerInvariant()).Select(m => Singular(m.Value))
            .Where(w => w.Length > 0 && !StopWords.Contains(w)).ToList();
        return words;
    }

    private static string Singular(string word) =>
        word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
        : word.Length > 4 && word.EndsWith("ses", StringComparison.Ordinal) ? word[..^2]
        : word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1]
        : word;

    // ---- Matching ----------------------------------------------------------------------------------------------

    /// <summary>
    /// How well an item fits a need, 0 when it does not: 100 when every word of the need is in the item's name or
    /// category, 70 when the need is the item's category, 40 when some word of the need is. Order, not truth: the AI
    /// can only choose among the items that score above 0.
    /// </summary>
    public static int Match(ResourceNeed need, CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(need);
        ArgumentNullException.ThrowIfNull(item);
        var wanted = Tokens(need.Label);
        if (wanted.Count == 0)
        {
            return 0;
        }

        var name = Tokens(item.Name).ToHashSet(StringComparer.Ordinal);
        var category = Tokens(item.Category).ToHashSet(StringComparer.Ordinal);
        var all = name.Union(category).ToHashSet(StringComparer.Ordinal);
        if (wanted.All(all.Contains))
        {
            return 100;
        }

        if (Key(item.Category) == need.Key || wanted.All(category.Contains))
        {
            return 70;
        }

        return wanted.Any(all.Contains) ? 40 : 0;
    }

    /// <summary>
    /// The items for a need, best first: match score, then in stock, then dearer last (cheaper first), then name and id,
    /// so the order is the same on every run. At most <paramref name="take"/>.
    /// </summary>
    public static IReadOnlyList<CatalogItem> Candidates(ResourceNeed need, IEnumerable<CatalogItem> catalog, int take)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return
        [
            .. catalog.Where(i => i.IsActive).Select(i => (Item: i, Score: Match(need, i))).Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).ThenByDescending(x => x.Item.Available > 0).ThenBy(x => x.Item.DailyRate)
                .ThenBy(x => x.Item.Name, StringComparer.Ordinal).ThenBy(x => x.Item.Id)
                .Take(take).Select(x => x.Item),
        ];
    }

    // ---- Quantities -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The baseline quantity: the need's own quantity if it has one (from the organizer, the plan or the request); else
    /// <c>max(min, ceil(attendees × ratio))</c> of the first ratio rule whose word is in the label; else 1. Never above the maximum.
    /// </summary>
    public static int Baseline(ResourceNeed need, int attendees, IReadOnlyDictionary<string, ResourceRatio> ratios, int maxQuantity)
    {
        ArgumentNullException.ThrowIfNull(need);
        ArgumentNullException.ThrowIfNull(ratios);
        int value;
        if (need.RequestedQuantity is { } given)
        {
            value = given;
        }
        else
        {
            value = 1;
            foreach (var word in Tokens(need.Label))
            {
                if (ratios.TryGetValue(word, out var ratio))
                {
                    value = Math.Max(ratio.Min, (int)Math.Ceiling(Math.Max(attendees, 0) * ratio.PerAttendee));
                    break;
                }
            }
        }

        return Math.Clamp(value, 1, maxQuantity);
    }

    /// <summary>The band a model's total for a need must lie in: the baseline ±<paramref name="percent"/> (at least 1, at most the maximum).</summary>
    public static ResourceBand Band(int baseline, int percent, int maxQuantity) =>
        new(Math.Max(1, (int)Math.Floor(baseline * (100 - percent) / 100m)),
            Math.Min(maxQuantity, Math.Max(baseline, (int)Math.Ceiling(baseline * (100 + percent) / 100m))));

    /// <summary>
    /// Moves a list of chosen quantities into the band: above the maximum, the last items give up units (an item that
    /// would fall below 1 is dropped); below the minimum, the first item takes the rest. Returns the new quantities and
    /// whether anything changed.
    /// </summary>
    public static (IReadOnlyList<int> Quantities, bool Clamped) Clamp(IReadOnlyList<int> quantities, ResourceBand band)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        if (quantities.Count == 0)
        {
            return (quantities, false);
        }

        var list = quantities.ToList();
        var total = list.Sum();
        if (total > band.Max)
        {
            var excess = total - band.Max;
            for (var i = list.Count - 1; i >= 0 && excess > 0; i--)
            {
                var cut = Math.Min(excess, list[i] - (i == 0 ? 1 : 0));
                list[i] -= cut;
                excess -= cut;
            }

            list.RemoveAll(q => q <= 0);
        }
        else if (total < band.Min)
        {
            list[0] += band.Min - total;
        }

        return (list, !list.SequenceEqual(quantities));
    }

    // ---- The rule-based choice ----------------------------------------------------------------------------------

    /// <summary>
    /// The candidates a need may be filled from: those that match well (70 or more) when there are any, else all of them.
    /// Candidates must already be ordered best first. The model is offered the same set, so it cannot pick a partial match.
    /// </summary>
    public static IReadOnlyList<CatalogItem> TopTier(ResourceNeed need, IReadOnlyList<CatalogItem> candidates)
    {
        ArgumentNullException.ThrowIfNull(need);
        ArgumentNullException.ThrowIfNull(candidates);
        return candidates.Count > 0 && Match(need, candidates[0]) >= 70 ? [.. candidates.Where(c => Match(need, c) >= 70)] : candidates;
    }

    /// <summary>
    /// Fills the baseline from the best candidates in order, each as far as it is free at the peak; any remainder goes on
    /// the last chosen item (or the best candidate when none is free) and shows as a shortage. Candidates that are left
    /// are the alternatives.
    /// </summary>
    public static ResourceLine BuildLine(
        ResourceNeed need, IReadOnlyList<CatalogItem> candidates, int baseline, ResourceBand band, int maxItems, ResourcePricing price,
        string currency)
    {
        ArgumentNullException.ThrowIfNull(need);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(price);
        if (candidates.Count == 0)
        {
            return new ResourceLine(need.Key, need.Label, need.Source, need.Notes, baseline, band, need.RequestedQuantity, [], [], 0,
                Money.Format(0m), ResourceLineStatuses.NoCandidates, "Nothing in the equipment catalog matches this need.");
        }

        // A partial match (some words of the need, score 40) is never used to fill a need that has better matches, even
        // when those are out of stock: a microphone stand does not stand in for a wireless microphone kit. It stays an alternative.
        var fillFrom = TopTier(need, candidates);
        var picks = new List<(CatalogItem Item, int Quantity)>();
        var remaining = baseline;
        foreach (var c in fillFrom)
        {
            if (remaining == 0 || picks.Count >= maxItems)
            {
                break;
            }

            var take = Math.Min(remaining, c.Available);
            if (take > 0)
            {
                picks.Add((c, take));
                remaining -= take;
            }
        }

        if (remaining > 0)
        {
            if (picks.Count == 0)
            {
                picks.Add((candidates[0], remaining));
            }
            else
            {
                var last = picks[^1];
                picks[^1] = (last.Item, last.Quantity + remaining);
            }
        }

        var items = picks.Select((p, i) => ItemOf(p.Item, i + 1, p.Quantity, price,
            $"Best match for “{need.Label}”: {p.Item.Available} free at the busiest moment.", [], null)).ToList();
        var chosen = picks.Select(p => p.Item.Id).ToHashSet();
        var alternatives = candidates.Where(c => !chosen.Contains(c.Id)).Select(AlternativeOf).ToList();
        return Assemble(need, baseline, band, items, alternatives, null);
    }

    public static ResourceLine Assemble(
        ResourceNeed need, int baseline, ResourceBand band, IReadOnlyList<ResourceItem> items, IReadOnlyList<ResourceAlternative> alternatives,
        string? note)
    {
        ArgumentNullException.ThrowIfNull(need);
        ArgumentNullException.ThrowIfNull(items);
        var shortage = items.Sum(i => i.Shortage);
        var total = items.Sum(i => Money.TryParse(i.LineCost, out var cost) ? cost : 0m);
        return new ResourceLine(need.Key, need.Label, need.Source, need.Notes, baseline, band, need.RequestedQuantity, items, alternatives,
            shortage, Money.Format(total), shortage > 0 ? ResourceLineStatuses.Shortage : ResourceLineStatuses.Ok, note);
    }

    public static ResourceItem ItemOf(
        CatalogItem c, int rank, int quantity, ResourcePricing price, string? reason, IReadOnlyList<string> caveats, string? substitution)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(price);
        var cost = price(c.DailyRate, quantity);
        var shortage = Math.Max(0, quantity - c.Available);
        return new ResourceItem(c.Id, rank, c.Name, c.Sku, c.Category, c.IsSerialized, quantity, c.Capacity, c.PeakDemand, c.Available,
            shortage, Money.Format(c.DailyRate), cost.Days, Money.Format(cost.Amount), c.Currency, c.HeldByEvent, reason, caveats, substitution,
            shortage > 0 ? ResourceAvailabilityStates.Short : ResourceAvailabilityStates.Available);
    }

    public static ResourceAlternative AlternativeOf(CatalogItem c) =>
        new(c.Id, c.Name, c.Category, c.IsSerialized, c.Available, Money.Format(c.DailyRate), c.Currency);

    private static string Collapse(string text) => Spaces().Replace(text ?? "", " ").Trim();

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    [GeneratedRegex("[a-z0-9]+", RegexOptions.None, 100)]
    private static partial Regex Words();

    [GeneratedRegex(@"\s+", RegexOptions.None, 100)]
    private static partial Regex Spaces();

    internal static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
