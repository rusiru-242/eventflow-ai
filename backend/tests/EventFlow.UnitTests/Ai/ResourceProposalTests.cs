using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Ai;
using FluentAssertions;

namespace EventFlow.UnitTests.Ai;

/// <summary>Each intake rule of an equipment proposal, and what the backend rebuilds from the run's own facts.</summary>
public class ResourceProposalTests
{
    private static readonly ResourcePricing Price = (rate, quantity) => (rate * quantity, 1);
    private static readonly TimeWindowDto Window = new(new DateTime(2027, 6, 1, 4, 0, 0, DateTimeKind.Utc), new DateTime(2027, 6, 1, 8, 0, 0, DateTimeKind.Utc));

    private static CatalogItem Item(string name, int capacity = 100, int peak = 0, decimal rate = 100m, bool active = true) =>
        new(Guid.NewGuid(), name, name.ToUpperInvariant(), "Furniture", "Staff text", false, active, "LKR", rate, capacity, peak, 0);

    private sealed record Scene(ResourceRunFacts Facts, CatalogItem A, CatalogItem B, CatalogItem Other, Dictionary<Guid, CatalogItem> Live);

    private static Scene NewScene(int baseline = 100, CatalogItem? a = null, CatalogItem? b = null)
    {
        a ??= Item("Chair a", capacity: 150);
        b ??= Item("Chair b", capacity: 150);
        var other = Item("Microphone", capacity: 10);
        var chair = new AiResourceNeed("chair", "Chairs", null, baseline, ResourceRules.Band(baseline, 25, 10_000),
            [Candidate(a), Candidate(b)]);
        var mic = new AiResourceNeed("microphone", "Microphones", null, 4, ResourceRules.Band(4, 25, 10_000), [Candidate(other)]);
        var facts = new ResourceRunFacts(
            new AiResourceRunInput(new AiResourceEvent("Gala", null, 100, "Asia/Colombo", "LKR"), Window, [chair, mic]),
            [new ResourceNeed("chair", "Chairs", null, ResourceSources.Plan, null), new ResourceNeed("microphone", "Microphones", 4, ResourceSources.Organizer, null)],
            new ResourceFilters(), "LKR");
        return new Scene(facts, a, b, other, new[] { a, b, other }.ToDictionary(x => x.Id));
    }

    private static AiResourceCandidate Candidate(CatalogItem c) =>
        new(c.Id, c.Name, c.Category, null, c.IsSerialized, c.Capacity, c.Available, "100.00", "LKR");

    private static ResourceChoiceInput Choice(CatalogItem item, int quantity, string reason = "Fits.", string? cost = null, string? sub = null,
        IReadOnlyList<string>? caveats = null) => new(item.Id, quantity, reason, caveats, sub, cost);

    private static ProposalSubmissionInput Input(ResourceProposalInput? resources, string total = "0.00") => new(
        Guid.NewGuid(), Guid.NewGuid(), "1.0",
        new RequirementsSummary(100, null, null, EventFormat.InPerson, [], null, null, "Chairs."), [], [],
        new ProposalCostEstimate([], total, "LKR"), [], [], [], null, null, resources);

    private static ResourceProposalOutcome Evaluate(Scene s, ResourceProposalInput? resources, string total = "0.00") =>
        ResourceProposals.Evaluate(Input(resources, total), s.Facts, s.Live, Price, 3, 10_000);

    private static ProposalValidationResult Rule(ResourceProposalOutcome o, string code) => o.Results.Single(r => r.RuleCode == code);

    private static ResourceProposalInput Both(Scene s, params ResourceChoiceInput[] chairs) => new(
    [
        new ResourceLineInput("chair", chairs),
        new ResourceLineInput("microphone", [Choice(s.Other, 4)]),
    ]);

    [Fact]
    public void A_clean_proposal_is_valid_and_every_fact_is_rebuilt_by_the_backend()
    {
        var s = NewScene();
        var outcome = Evaluate(s, Both(s, Choice(s.A, 100, "Good chair.", caveats: ["Check the aisle."], sub: "Folding works too.")));

        outcome.IsValid.Should().BeTrue(string.Join(" | ", outcome.Results.Where(r => !r.Passed).Select(r => r.Message)));
        var line = outcome.Section.Lines.Single(l => l.NeedKey == "chair");
        var item = line.Items.Single();
        (item.Name, item.Quantity, item.Available, item.Shortage, item.LineCost, item.DailyRate).Should().Be(("Chair a", 100, 150, 0, "10000.00", "100.00"));
        item.Reason.Should().Be("Good chair.");
        item.Caveats.Should().Equal("Check the aisle.");
        item.SubstitutionNote.Should().Be("Folding works too.");
        line.Alternatives.Select(a => a.Name).Should().Equal("Chair b");
        outcome.Section.Provenance.Should().Be(ShortlistProvenance.AiAssisted);
    }

    [Fact]
    public void A_model_supplied_cost_anywhere_rejects_the_proposal()
    {
        var s = NewScene();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, cost: "1.00"))), "NO_MODEL_COST").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100)), total: "5.00"), "NO_MODEL_COST").Passed.Should().BeFalse();
        Evaluate(s, Both(s, Choice(s.A, 100))).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Unknown_ids_unknown_needs_and_ids_of_another_need_are_rejected()
    {
        var s = NewScene();
        var invented = new ResourceChoiceInput(Guid.NewGuid(), 100, "Invented.");
        Rule(Evaluate(s, Both(s, invented)), "UNKNOWN_ITEM").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.Other, 100))), "UNKNOWN_ITEM").Passed.Should().BeFalse("an item of another need is not a candidate of this one");
        var unknownNeed = new ResourceProposalInput([new ResourceLineInput("fog", [Choice(s.A, 1)])]);
        Rule(Evaluate(s, unknownNeed), "UNKNOWN_NEED").Passed.Should().BeFalse();
        var twice = new ResourceProposalInput([new ResourceLineInput("chair", [Choice(s.A, 100)]), new ResourceLineInput("chair", [Choice(s.B, 100)])]);
        Rule(Evaluate(s, twice), "DUPLICATE_NEED").Passed.Should().BeFalse();
    }

    [Fact]
    public void A_duplicate_item_too_many_items_and_bad_quantities_are_rejected()
    {
        var s = NewScene();
        Rule(Evaluate(s, Both(s, Choice(s.A, 50), Choice(s.A, 50))), "DUPLICATE_ITEM").Passed.Should().BeFalse();
        var many = Both(s, Choice(s.A, 25), Choice(s.B, 25), Choice(s.A, 25), Choice(s.B, 25));
        Rule(Evaluate(s, many), "ITEM_COUNT").Passed.Should().BeFalse();
        foreach (var bad in new[] { 0, -5, 10_001, int.MaxValue })
        {
            Rule(Evaluate(s, Both(s, Choice(s.A, bad))), "QUANTITY_RANGE").Passed.Should().BeFalse($"{bad}");
        }
    }

    [Fact]
    public void Quantities_outside_the_band_are_clamped_and_reported_not_rejected()
    {
        var s = NewScene(baseline: 100); // band 75–125
        var high = Evaluate(s, Both(s, Choice(s.A, 400)));
        high.IsValid.Should().BeTrue();
        high.Section.Lines.Single(l => l.NeedKey == "chair").Items.Single().Quantity.Should().Be(125);
        Rule(high, "QUANTITY_CLAMPED").Severity.Should().Be(ValidationSeverity.Warning);
        var low = Evaluate(s, Both(s, Choice(s.A, 10)));
        low.Section.Lines.Single(l => l.NeedKey == "chair").Items.Single().Quantity.Should().Be(75);
        var inside = Evaluate(s, Both(s, Choice(s.A, 100)));
        inside.Results.Should().NotContain(r => r.RuleCode == "QUANTITY_CLAMPED");
    }

    [Fact]
    public void A_quantity_above_what_is_free_is_flagged_as_a_shortage_not_rejected()
    {
        var s = NewScene(baseline: 100, a: Item("Chair a", capacity: 100, peak: 70));
        var outcome = Evaluate(s, Both(s, Choice(s.A, 100)));
        outcome.IsValid.Should().BeTrue();
        var line = outcome.Section.Lines.Single(l => l.NeedKey == "chair");
        line.Items.Single().Should().Match<ResourceItem>(i => i.Available == 30 && i.Shortage == 70 && i.Availability == ResourceAvailabilityStates.Short);
        line.Status.Should().Be(ResourceLineStatuses.Shortage);
        Rule(outcome, "SHORTAGE").Severity.Should().Be(ValidationSeverity.Info);
    }

    [Fact]
    public void An_inactive_item_blocks_the_proposal()
    {
        var a = Item("Chair a", capacity: 150, active: false);
        var s = NewScene(a: a);
        Rule(Evaluate(s, Both(s, Choice(s.A, 100))), "ITEM_ACTIVE").Passed.Should().BeFalse();
    }

    [Theory]
    [InlineData("See https://evil.example/pay")]
    [InlineData("Mail me at x@evil.example")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("click [here](http://x.y)")]
    public void Links_addresses_and_markup_in_text_are_rejected(string text)
    {
        var s = NewScene();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, reason: text))), "NO_LINKS").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, sub: text))), "NO_LINKS").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, caveats: [text]))), "NO_LINKS").Passed.Should().BeFalse();
    }

    [Fact]
    public void Text_limits_apply_to_reasons_caveats_and_notes()
    {
        var s = NewScene();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, reason: new string('a', 301)))), "TEXT_LIMITS").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, reason: ""))), "TEXT_LIMITS").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, caveats: Enumerable.Repeat("x", 6).ToList()))), "TEXT_LIMITS").Passed.Should().BeFalse();
        Rule(Evaluate(s, Both(s, Choice(s.A, 100, caveats: [new string('c', 201)]))), "TEXT_LIMITS").Passed.Should().BeFalse();
    }

    [Fact]
    public void A_need_the_model_left_out_keeps_the_rule_based_choice_with_a_warning()
    {
        var s = NewScene();
        var outcome = Evaluate(s, new ResourceProposalInput([new ResourceLineInput("chair", [Choice(s.A, 100)])]));
        outcome.IsValid.Should().BeTrue();
        var mic = outcome.Section.Lines.Single(l => l.NeedKey == "microphone");
        mic.Items.Should().ContainSingle().Which.Reason.Should().Contain("Best match");
        Rule(outcome, "COVERAGE").Severity.Should().Be(ValidationSeverity.Warning);
    }

    [Fact]
    public void A_missing_section_is_rejected_and_the_section_still_falls_back_to_rules()
    {
        var s = NewScene();
        var outcome = Evaluate(s, null);
        Rule(outcome, "RESOURCES_PRESENT").Passed.Should().BeFalse();
        outcome.IsValid.Should().BeFalse();
        outcome.Section.Lines.Should().HaveCount(2);
    }

    [Fact]
    public void The_same_input_always_gives_the_same_section()
    {
        var s = NewScene();
        var input = Both(s, Choice(s.A, 60), Choice(s.B, 70));
        Evaluate(s, input).Section.Should().BeEquivalentTo(Evaluate(s, input).Section);
    }
}
