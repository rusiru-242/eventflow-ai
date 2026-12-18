using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Ai;
using FluentAssertions;

namespace EventFlow.UnitTests.Ai;

/// <summary>Need lines, matching, baselines, the clamping band and the rule-based choice (pure, deterministic).</summary>
public class ResourceRulesTests
{
    private static readonly IReadOnlyDictionary<string, ResourceRatio> Ratios = new AiServiceOptions().ResourceRatios;
    private static readonly ResourcePricing Price = (rate, quantity) => (rate * quantity * 2, 2);

    private static CatalogItem Item(string name, string category = "Furniture", int capacity = 100, int peak = 0, decimal rate = 100m,
        bool serialized = false, bool active = true) =>
        new(Guid.NewGuid(), name, name.ToUpperInvariant(), category, null, serialized, active, "LKR", rate, capacity, peak, 0);

    private static ResourceNeed Need(string label, int? quantity = null) =>
        new(ResourceRules.Key(label), label, quantity, ResourceSources.Organizer, null);

    // ---- need lines ---------------------------------------------------------------------------------------------

    [Fact]
    public void Needs_are_normalised_trimmed_singular_and_merged_in_the_order_given()
    {
        var needs = ResourceRules.Normalise(
        [
            new("  Chairs ", 100, ResourceSources.Organizer, null),
            new("chair", 300, ResourceSources.Plan, "stacking"),
            new("Wireless  microphones", null, ResourceSources.Plan, null),
            new("Wireless microphone", 4, ResourceSources.Request, null),
            new("   ", 5, ResourceSources.Plan, null),
            new("the", 5, ResourceSources.Plan, null),
        ], 12, 10_000);

        needs.Select(n => n.Key).Should().Equal("chair", "wireless-microphone");
        needs[0].RequestedQuantity.Should().Be(100, "the first stated quantity wins");
        needs[0].Source.Should().Be(ResourceSources.Organizer);
        needs[0].Notes.Should().Be("stacking");
        needs[1].RequestedQuantity.Should().Be(4, "a later line fills a missing quantity");
    }

    [Fact]
    public void Needs_are_capped_and_quantities_are_bounded()
    {
        var raw = Enumerable.Range(0, 30).Select(i => new ResourceRules.RawNeed($"Item{(char)('a' + i % 26)}{i}", i == 0 ? 999_999 : 1, ResourceSources.Plan, null));
        var needs = ResourceRules.Normalise(raw, 5, 10_000);
        needs.Should().HaveCount(5);
        needs[0].RequestedQuantity.Should().Be(10_000);
        ResourceRules.Normalise([new(new string('x', 500), -3, ResourceSources.Plan, null)], 5, 10)[0].Should().Match<ResourceNeed>(
            n => n.Label.Length <= ResourceRules.MaxLabel && n.RequestedQuantity == null);
    }

    // ---- matching and candidates ------------------------------------------------------------------------------

    [Fact]
    public void Matching_scores_name_then_category_then_a_partial_word_and_ignores_the_rest()
    {
        var need = Need("Wireless microphones");
        ResourceRules.Match(need, Item("Wireless microphone kit", "Audio")).Should().Be(100);
        ResourceRules.Match(Need("audio"), Item("Mixing console", "Audio")).Should().Be(100, "a need that is a category word matches its items");
        ResourceRules.Match(need, Item("Handheld microphone", "Audio")).Should().Be(40);
        ResourceRules.Match(need, Item("Banquet chair")).Should().Be(0);
        ResourceRules.Match(Need("chairs"), Item("Banquet chair")).Should().Be(100);
        ResourceRules.Match(Need("Video & Projection"), Item("Full HD projector", "Video & Projection")).Should().Be(100);
        ResourceRules.Match(Need(""), Item("Banquet chair")).Should().Be(0);
    }

    [Fact]
    public void Candidates_are_ordered_by_match_then_stock_then_price_then_name_and_capped()
    {
        var best = Item("Chair standard", rate: 300m);
        var cheaper = Item("Chair folding", rate: 100m);
        var none = Item("Chair rental", capacity: 10, peak: 10, rate: 50m);
        var partial = Item("Seat cushion", rate: 10m);
        var inactive = Item("Chair gold", active: false);
        var catalog = new[] { none, best, partial, inactive, cheaper };

        var ranked = ResourceRules.Candidates(Need("chair"), catalog, 10);
        ranked.Select(c => c.Name).Should().Equal("Chair folding", "Chair standard", "Chair rental");
        ResourceRules.Candidates(Need("chair"), catalog.Reverse(), 10).Should().Equal(ranked, "the order does not depend on the input order");
        ResourceRules.Candidates(Need("chair"), catalog, 2).Should().HaveCount(2);
    }

    // ---- baselines and the band -----------------------------------------------------------------------------------

    [Theory]
    [InlineData("Chairs", null, 250, 250)] // one per guest
    [InlineData("Round tables", null, 250, 25)] // one per ten guests
    [InlineData("Wireless microphones", null, 50, 2)] // never below the rule's minimum
    [InlineData("Projector", null, 500, 5)]
    [InlineData("Fog machine", null, 500, 1)] // no rule: one
    [InlineData("Chairs", 40, 250, 40)] // an own quantity wins over the ratio
    [InlineData("Chairs", 90_000, 250, 10_000)] // never above the maximum
    public void Baselines_use_the_needs_own_quantity_else_the_per_attendee_ratio_else_one(string label, int? quantity, int attendees, int expected) =>
        ResourceRules.Baseline(Need(label, quantity), attendees, Ratios, 10_000).Should().Be(expected);

    [Theory]
    [InlineData(100, 25, 75, 125)]
    [InlineData(1, 25, 1, 2)]
    [InlineData(3, 25, 2, 4)]
    [InlineData(100, 0, 100, 100)]
    [InlineData(10_000, 25, 7_500, 10_000)]
    public void The_band_is_the_baseline_plus_or_minus_a_percentage_within_bounds(int baseline, int percent, int min, int max) =>
        ResourceRules.Band(baseline, percent, 10_000).Should().Be(new ResourceBand(min, max));

    [Theory]
    [InlineData(new[] { 100 }, 75, 125, new[] { 100 }, false)]
    [InlineData(new[] { 400 }, 75, 125, new[] { 125 }, true)]
    [InlineData(new[] { 50, 60, 70 }, 75, 125, new[] { 50, 60, 15 }, true)]
    [InlineData(new[] { 100, 100 }, 75, 125, new[] { 100, 25 }, true)]
    [InlineData(new[] { 10 }, 75, 125, new[] { 75 }, true)]
    [InlineData(new[] { 60, 80 }, 75, 125, new[] { 60, 65 }, true)]
    public void Quantities_outside_the_band_are_moved_into_it(int[] given, int min, int max, int[] expected, bool clamped)
    {
        var (quantities, changed) = ResourceRules.Clamp(given, new ResourceBand(min, max));
        quantities.Should().Equal(expected);
        changed.Should().Be(clamped);
        quantities.Sum().Should().BeInRange(min, max);
    }

    [Fact]
    public void Clamping_drops_items_it_empties_and_leaves_the_first_with_at_least_one()
    {
        var (quantities, _) = ResourceRules.Clamp([5, 5, 5], new ResourceBand(1, 6));
        quantities.Should().Equal(5, 1);
        ResourceRules.Clamp([], new ResourceBand(1, 2)).Quantities.Should().BeEmpty();
    }

    // ---- the rule-based choice ----------------------------------------------------------------------------------

    [Fact]
    public void The_rule_based_line_fills_from_what_is_free_and_leaves_the_rest_as_a_shortage_on_the_last_item()
    {
        var a = Item("Chair a", capacity: 10, rate: 100m);
        var b = Item("Chair b", capacity: 10, peak: 4, rate: 120m);
        var c = Item("Chair c", capacity: 50, rate: 200m);
        var line = ResourceRules.BuildLine(Need("chair"), [a, b, c], 30, new ResourceBand(23, 38), 2, Price, "LKR");

        line.Items.Select(i => (i.Name, i.Quantity)).Should().Equal(("Chair a", 10), ("Chair b", 20));
        line.Items[1].Shortage.Should().Be(14, "only 6 are free at the peak");
        line.Shortage.Should().Be(14);
        line.Status.Should().Be(ResourceLineStatuses.Shortage);
        line.Alternatives.Select(x => x.Name).Should().Equal("Chair c");
        line.Items[0].LineCost.Should().Be("2000.00", "rate 100 × 10 units × 2 days, computed by the backend");
        line.LineTotal.Should().Be("6800.00");
        line.Items.Should().OnlyContain(i => i.Reason != null && i.Reason.Contains("Best match"));
    }

    [Fact]
    public void A_line_that_fits_is_ok_and_a_line_with_nothing_free_still_names_the_best_item_as_short()
    {
        var fits = ResourceRules.BuildLine(Need("chair"), [Item("Chair a", capacity: 50)], 30, new ResourceBand(23, 38), 3, Price, "LKR");
        fits.Status.Should().Be(ResourceLineStatuses.Ok);
        fits.Shortage.Should().Be(0);

        var full = ResourceRules.BuildLine(Need("chair"), [Item("Chair a", capacity: 5, peak: 5)], 30, new ResourceBand(23, 38), 3, Price, "LKR");
        full.Items.Should().ContainSingle().Which.Should().Match<ResourceItem>(i => i.Quantity == 30 && i.Shortage == 30 && i.Available == 0);
        full.Status.Should().Be(ResourceLineStatuses.Shortage);
    }

    [Fact]
    public void A_partial_match_is_never_used_to_fill_a_need_that_has_better_matches()
    {
        var kit = Item("Wireless microphone kit", "Audio", capacity: 4, peak: 4);
        var stand = Item("Microphone stand", "Audio", capacity: 30);
        var line = ResourceRules.BuildLine(Need("Wireless microphone kit", 2), ResourceRules.Candidates(Need("Wireless microphone kit"), [stand, kit], 5),
            2, new ResourceBand(1, 3), 3, Price, "LKR");
        line.Items.Should().ContainSingle().Which.Name.Should().Be("Wireless microphone kit");
        line.Status.Should().Be(ResourceLineStatuses.Shortage);
        line.Alternatives.Should().ContainSingle().Which.Name.Should().Be("Microphone stand");

        // With nothing better, a partial match is still offered.
        var only = ResourceRules.BuildLine(Need("Wireless microphone kit", 2), [stand], 2, new ResourceBand(1, 3), 3, Price, "LKR");
        only.Items.Should().ContainSingle().Which.Name.Should().Be("Microphone stand");
    }

    [Fact]
    public void The_model_is_offered_only_the_best_tier_of_candidates()
    {
        var need = Need("Wireless microphone kit");
        var kit = Item("Wireless microphone kit", "Audio");
        var stand = Item("Microphone stand", "Audio");
        ResourceRules.TopTier(need, [kit, stand]).Should().Equal(kit);
        ResourceRules.TopTier(need, [stand]).Should().Equal(stand);
        ResourceRules.TopTier(need, []).Should().BeEmpty();
    }

    [Theory]
    [InlineData("🎤🎤")]
    [InlineData("!!! ???")]
    [InlineData("the of and")]
    public void A_need_with_no_usable_word_is_dropped_not_guessed(string label)
    {
        ResourceRules.Normalise([new(label, null, ResourceSources.Organizer, null)], 5, 10_000).Should().BeEmpty();
    }

    [Fact]
    public void Unusual_item_names_never_rank_oddly()
    {
        var need = Need("Wireless microphone");
        // A name with no word of the need scores 0 and is never offered; punctuation and case do not change a match.
        ResourceRules.Match(need, Item("Ω-7 ☃ gizmo", "Misc")).Should().Be(0);
        ResourceRules.Match(need, Item("WIRELESS-MICROPHONE (pro)", "Audio")).Should().Be(100);
        ResourceRules.Match(need, Item("", "Audio")).Should().Be(0);
        // Words of the need spread over name and category still count as a full match (100); equal scores tie-break by name,
        // so the order is stable, and a one-word match comes last.
        var byName = Item("Wireless microphone kit", "Audio");
        var byCategory = Item("Gizmo", "Wireless microphone");
        var partial = Item("Microphone stand", "Audio");
        var ranked = ResourceRules.Candidates(need, [partial, byCategory, byName], 5);
        ranked.Select(i => i.Name).Should().Equal("Gizmo", "Wireless microphone kit", "Microphone stand");
        ResourceRules.Candidates(need, [partial, byCategory, byName], 5).Select(i => i.Id)
            .Should().Equal(ranked.Select(i => i.Id), "the order is the same on every call");
    }

    [Fact]
    public void An_unknown_need_word_gets_the_safe_baseline_of_one_and_the_ratios_are_configurable()
    {
        ResourceRules.Baseline(Need("zorblax"), 500, Ratios, 10_000).Should().Be(1, "no ratio rule knows the word, so nothing is scaled up");
        var custom = new Dictionary<string, ResourceRatio> { ["zorblax"] = new(0.5m, 2) };
        ResourceRules.Baseline(Need("zorblax"), 101, custom, 10_000).Should().Be(51);
        ResourceRules.Baseline(Need("zorblax"), 1, custom, 10_000).Should().Be(2, "the configured minimum applies");
        ResourceRules.Baseline(Need("zorblax"), 1_000_000, custom, 300).Should().Be(300, "the maximum caps it");
    }

    [Fact]
    public void A_need_without_candidates_is_an_honest_empty_line()
    {
        var line = ResourceRules.BuildLine(Need("fog machine"), [], 1, new ResourceBand(1, 2), 3, Price, "LKR");
        line.Status.Should().Be(ResourceLineStatuses.NoCandidates);
        line.Items.Should().BeEmpty();
        line.LineTotal.Should().Be("0.00");
    }

    [Fact]
    public void Serialized_and_quantity_items_use_the_same_capacity_and_the_rule_based_list_is_deterministic()
    {
        var kit = Item("Projector kit", "Video", capacity: 3, serialized: true);
        var stock = Item("Projector cable", "Video", capacity: 40);
        var first = ResourceRules.BuildLine(Need("projector"), [kit, stock], 5, new ResourceBand(4, 7), 3, Price, "LKR");
        var again = ResourceRules.BuildLine(Need("projector"), [kit, stock], 5, new ResourceBand(4, 7), 3, Price, "LKR");
        first.Should().BeEquivalentTo(again);
        first.Items[0].IsSerialized.Should().BeTrue();
        first.Items.Sum(i => i.Quantity).Should().Be(5);
    }
}
