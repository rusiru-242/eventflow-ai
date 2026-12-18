using EventFlow.Domain.Ai;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Venues;
using FluentAssertions;

namespace EventFlow.UnitTests.Ai;

/// <summary>The venue score (pure, deterministic, bounded model influence) and each intake rule of a venue shortlist.</summary>
public class VenueScoringTests
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static ScoringInput Venue(string name, int capacity, decimal price, params string[] features) =>
        new(Guid.NewGuid(), name, capacity, price, features.ToHashSet(StringComparer.Ordinal));

    [Theory]
    [InlineData(80, 100, 40)] // exactly 80% full: all points
    [InlineData(100, 100, 40)]
    [InlineData(40, 100, 20)] // half of the 80% target
    [InlineData(10, 1000, 1)]
    public void Capacity_points_reward_a_well_filled_hall(int attendees, int capacity, int expected) =>
        VenueScoring.CapacityScore(attendees, capacity).Should().Be(expected);

    [Fact]
    public void Price_points_use_the_ceiling_when_there_is_one_and_the_cheapest_otherwise()
    {
        VenueScoring.PriceScore(0m, 1000m, 0m).Should().Be(30);
        VenueScoring.PriceScore(500m, 1000m, 500m).Should().Be(15);
        VenueScoring.PriceScore(1000m, 1000m, 500m).Should().Be(0);
        VenueScoring.PriceScore(200m, null, 100m).Should().Be(15);
    }

    [Fact]
    public void Feature_points_split_twenty_required_and_ten_preferred()
    {
        var required = new HashSet<string> { "STAGE", "WIFI" };
        var preferred = new HashSet<string> { "PARKING" };
        VenueScoring.FeatureScore(new HashSet<string> { "STAGE", "WIFI", "PARKING" }, required, preferred).Should().Be(30);
        VenueScoring.FeatureScore(new HashSet<string> { "STAGE" }, required, preferred).Should().Be(10);
        VenueScoring.FeatureScore(new HashSet<string>(), None, None).Should().Be(30);
    }

    [Fact]
    public void The_same_input_gives_the_same_order_every_time_whatever_the_input_order()
    {
        var venues = Enumerable.Range(0, 12).Select(i => Venue($"Hall {i % 4}", 100 + (i % 3) * 10, 1000m + (i % 2) * 100m)).ToList();
        var context = new ScoringContext(80, 5000m, None, None);
        var first = VenueScoring.Score(venues, context).Select(s => s.Venue.VenueId).ToList();
        for (var run = 0; run < 25; run++)
        {
            var shuffled = venues.OrderBy(_ => Guid.NewGuid()).ToList();
            VenueScoring.Score(shuffled, context).Select(s => s.Venue.VenueId).Should().Equal(first);
        }
    }

    [Fact]
    public void Ties_break_by_price_then_capacity_then_name_then_id()
    {
        var context = new ScoringContext(100, null, None, None);
        var a = Venue("B hall", 125, 1000m);
        var cheaper = Venue("Z hall", 125, 900m);
        var smaller = Venue("Y hall", 100, 1000m);
        var named = Venue("A hall", 125, 1000m);
        // All have capacity points 40 (≥ 80% full); prices differ so price points differ: only equal-price ones tie.
        var ordered = VenueScoring.Order(
            new[] { a, smaller, named }, v => 50m, v => new VenueTieBreak(v.VenueId, v.Name, v.Capacity, v.Price)).Select(v => v.Name);
        ordered.Should().Equal("Y hall", "A hall", "B hall"); // smaller capacity first, then name
        VenueScoring.Score([a, cheaper], context)[0].Venue.Should().Be(cheaper);
    }

    [Fact]
    public void The_model_can_move_a_venue_by_at_most_twenty_points()
    {
        VenueScoring.Final(60, null).Should().Be(VenueScoring.Final(60, VenueScoring.NeutralSoftFit));
        var best = VenueScoring.Final(60, 5m);
        var worst = VenueScoring.Final(60, 0m);
        (best - worst).Should().BeLessThanOrEqualTo(VenueScoring.ModelWeightPercent);
        VenueScoring.Final(60, 99m).Should().Be(best, "the soft fit is clamped");
        VenueScoring.Final(60, -4m).Should().Be(worst);
    }

    [Fact]
    public void A_perfect_model_score_cannot_lift_a_poor_venue_over_a_clearly_better_one()
    {
        VenueScoring.Final(90, 0m).Should().BeGreaterThan(VenueScoring.Final(60, 5m));
    }
}

public class VenueProposalsTests
{
    private static readonly TimeWindowDto Window = new(new DateTime(2027, 6, 1, 4, 0, 0, DateTimeKind.Utc), new DateTime(2027, 6, 1, 8, 0, 0, DateTimeKind.Utc));
    private static readonly VenueShortlistFilters Filters = new();

    private static PriceEstimate Price(string amount = "4000.00") => new(amount, "LKR", 4, 0, PricingBasis.Hourly);

    private static VenueShortlistEntry Candidate(string name, int total) =>
        new(Guid.NewGuid(), 1, name, "Colombo", 100, ["WIFI"], Price(), new VenueFit(total, 0, 0, total), [], [], total, null, null, [],
            VenueAvailabilityStates.Available);

    private static LiveVenue Live(VenueShortlistEntry c, bool active = true, string? price = null) =>
        new(c.VenueId, active, c.Name, c.City, c.Capacity, c.FeatureCodes, Price(price ?? "4000.00"));

    private static ProposalSubmissionInput Input(IReadOnlyList<VenueScoreInput>? scores, string? note = null, bool section = true) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "1.0",
            new RequirementsSummary(80, Window, 4, EventFormat.InPerson, [], null, null, "x"), [], [],
            new ProposalCostEstimate([], "0.00", "LKR"), [], [], [], null, section ? new VenueShortlistInput(scores ?? [], note) : null);

    private static VenueProposalOutcome Run(
        ProposalSubmissionInput input, IReadOnlyList<VenueShortlistEntry> candidates, Func<VenueShortlistEntry, LiveVenue>? live = null,
        IEnumerable<Guid>? free = null, int max = 10) =>
        VenueProposals.Evaluate(input, candidates, Window, Filters, candidates.ToDictionary(c => c.VenueId, c => (live ?? (x => Live(x)))(c)),
            (free ?? candidates.Select(c => c.VenueId)).ToHashSet(), max);

    private static string[] Failed(VenueProposalOutcome o) =>
        [.. o.Results.Where(r => !r.Passed && r.Severity == ValidationSeverity.Blocking).Select(r => r.RuleCode)];

    [Fact]
    public void A_good_shortlist_is_valid_and_ranked_by_the_backend_score()
    {
        var a = Candidate("Alpha", 50);
        var b = Candidate("Beta", 52);
        var outcome = Run(Input([new(a.VenueId, 5m, "Great fit"), new(b.VenueId, 1m, "Cramped", ["No stage"])]), [a, b]);

        outcome.IsValid.Should().BeTrue();
        outcome.Section.Provenance.Should().Be(ShortlistProvenance.AiAssisted);
        outcome.Section.Entries.Select(e => e.Name).Should().Equal("Alpha", "Beta"); // 50→60 vs 52→41.6+... model lifted Alpha
        outcome.Section.Entries.Select(e => e.Rank).Should().Equal(1, 2);
        outcome.Section.Entries[1].Caveats.Should().Equal("No stage");
    }

    [Fact]
    public void A_venue_that_is_not_in_the_candidate_list_rejects_the_proposal()
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, 3m, "ok"), new(Guid.NewGuid(), 3m, "ghost")]), [a])).Should().Contain("UNKNOWN_VENUE");
    }

    [Fact]
    public void A_venue_scored_twice_rejects_the_proposal()
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, 3m, "ok"), new(a.VenueId, 4m, "again")]), [a])).Should().Contain("DUPLICATE_VENUE");
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(5.1)]
    public void A_soft_fit_outside_zero_to_five_rejects_the_proposal(double score)
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, (decimal)score, "ok")]), [a])).Should().Contain("SOFT_FIT_RANGE");
    }

    [Fact]
    public void A_cost_from_the_model_rejects_the_proposal_and_is_never_used()
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, 3m, "ok", null, "1.00")]), [a])).Should().Contain("NO_MODEL_COST");

        var withCostLines = Input([new(a.VenueId, 3m, "ok")]) with
        {
            CostEstimate = new ProposalCostEstimate([new ProposalCostLine(EventFlow.Domain.Budgeting.BudgetCategory.Venue, "Hall", "5.00")], "5.00", "LKR"),
        };
        Failed(Run(withCostLines, [a])).Should().Contain("NO_MODEL_COST");
    }

    [Fact]
    public void The_price_shown_is_the_backends_even_when_the_proposal_is_valid()
    {
        var a = Candidate("Alpha", 50);
        var outcome = Run(Input([new(a.VenueId, 3m, "ok")]), [a], live: c => Live(c, price: "4321.00"));
        outcome.Section.Entries.Single().Price.Amount.Should().Be("4321.00");
    }

    [Fact]
    public void An_inactive_or_busy_venue_rejects_the_proposal_and_is_left_out()
    {
        var a = Candidate("Alpha", 50);
        var b = Candidate("Beta", 40);
        Failed(Run(Input([new(a.VenueId, 3m, "ok")]), [a, b], live: c => Live(c, active: c.VenueId != a.VenueId))).Should().Contain("VENUE_ACTIVE");
        var busy = Run(Input([new(a.VenueId, 3m, "ok")]), [a, b], free: [b.VenueId]);
        Failed(busy).Should().Contain("VENUE_AVAILABLE");
        busy.Section.Entries.Select(e => e.Name).Should().Equal("Beta");
    }

    [Theory]
    [InlineData("See https://evil.example/pay")]
    [InlineData("Mail me at x@evil.example")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("evil.com has it")]
    public void Links_and_markup_in_model_text_reject_the_proposal(string text)
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, 3m, text)]), [a])).Should().Contain("NO_LINKS");
        Failed(Run(Input([new(a.VenueId, 3m, "fine", [text])]), [a])).Should().Contain("NO_LINKS");
        Failed(Run(Input([new(a.VenueId, 3m, "fine")], note: text), [a])).Should().Contain("NO_LINKS");
    }

    [Fact]
    public void Text_limits_apply_to_the_reason_caveats_and_note()
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input([new(a.VenueId, 3m, "")]), [a])).Should().Contain("TEXT_LIMITS");
        Failed(Run(Input([new(a.VenueId, 3m, new string('x', 301))]), [a])).Should().Contain("TEXT_LIMITS");
        Failed(Run(Input([new(a.VenueId, 3m, "ok", ["1", "2", "3", "4", "5", "6"])]), [a])).Should().Contain("TEXT_LIMITS");
        Failed(Run(Input([new(a.VenueId, 3m, "ok", [new string('x', 201)])]), [a])).Should().Contain("TEXT_LIMITS");
        Failed(Run(Input([new(a.VenueId, 3m, "ok")], note: new string('x', 301)), [a])).Should().Contain("TEXT_LIMITS");
    }

    [Fact]
    public void A_missing_shortlist_or_too_many_entries_reject_the_proposal()
    {
        var a = Candidate("Alpha", 50);
        Failed(Run(Input(null, section: false), [a])).Should().Contain("SHORTLIST_PRESENT");
        var many = Enumerable.Range(0, 3).Select(i => Candidate($"V{i}", 10 + i)).ToList();
        Failed(Run(Input([.. many.Select(c => new VenueScoreInput(c.VenueId, 3m, "ok"))]), many, max: 2)).Should().Contain("ENTRY_COUNT");
    }

    [Fact]
    public void A_venue_the_model_skipped_keeps_a_neutral_soft_fit_and_only_warns()
    {
        var a = Candidate("Alpha", 50);
        var b = Candidate("Beta", 50);
        var outcome = Run(Input([new(a.VenueId, 3m, "ok")]), [a, b]);
        outcome.IsValid.Should().BeTrue();
        outcome.Results.Should().Contain(r => r.RuleCode == "COVERAGE" && r.Severity == ValidationSeverity.Warning);
        outcome.Section.Entries.Single(e => e.Name == "Beta").ModelSoftFit.Should().BeNull();
    }

    [Fact]
    public void Model_influence_is_bounded_so_a_hostile_top_score_cannot_win_against_a_much_better_venue()
    {
        var strong = Candidate("Strong", 90);
        var weak = Candidate("Weak", 40);
        var outcome = Run(Input([new(strong.VenueId, 0m, "Meh"), new(weak.VenueId, 5m, "Best ever")]), [strong, weak]);
        outcome.Section.Entries.Select(e => e.Name).Should().Equal("Strong", "Weak");
    }

    [Fact]
    public void The_same_proposal_gives_the_same_shortlist_every_time()
    {
        var all = Enumerable.Range(0, 8).Select(i => Candidate($"Hall {i % 3}", 50 + i % 2)).ToList();
        var scores = all.Select(c => new VenueScoreInput(c.VenueId, 2.5m, "ok")).ToList();
        var first = Run(Input(scores), all).Section.Entries.Select(e => e.VenueId).ToList();
        for (var i = 0; i < 20; i++)
        {
            Run(Input([.. scores.OrderBy(_ => Guid.NewGuid())]), [.. all.OrderBy(_ => Guid.NewGuid())])
                .Section.Entries.Select(e => e.VenueId).Should().Equal(first);
        }
    }
}
