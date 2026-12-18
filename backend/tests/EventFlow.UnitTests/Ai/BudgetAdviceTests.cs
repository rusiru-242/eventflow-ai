using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Ai;
using FluentAssertions;

namespace EventFlow.UnitTests.Ai;

/// <summary>Candidate fixes (computed on a copy by the rule engine) and the intake rules for the budget agent's text.</summary>
public class BudgetAdviceTests
{
    private static BudgetRule Rule(string code, BudgetRuleType type, string parameters, RuleSeverity severity = RuleSeverity.Blocking) =>
        new() { Code = code, Name = code, RuleType = type, Parameters = parameters, Severity = severity };

    private static readonly Guid Hall = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Sound = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Mirror = Guid.Parse("00000000-0000-0000-0000-0000000000a3");

    private static BudgetFixLine Line(Guid id, BudgetCategory c, string text, decimal qty, decimal unit, string? sourceRef = null) =>
        new(id, c, text, qty, unit, qty * unit, sourceRef is null ? BudgetItemSource.Manual : BudgetItemSource.Manual, sourceRef);

    private static List<BudgetFixLine> Lines() =>
    [
        Line(Hall, BudgetCategory.Venue, "Hall", 1, 60_000m),
        Line(Sound, BudgetCategory.Equipment, "Sound", 10, 3_000m),
        Line(Mirror, BudgetCategory.Equipment, "Held equipment", 2, 5_000m, "allocation:abc"),
    ];

    private static List<BudgetRule> OverLimitRules() =>
        [Rule("TOTAL", BudgetRuleType.TotalWithinLimit, "{}"), Rule("ITEM", BudgetRuleType.ItemAmountMax, """{"maxPercentOfTotal":40}""")];

    [Fact]
    public void Nothing_to_fix_when_every_rule_passes()
    {
        BudgetFixes.Generate(OverLimitRules(), 1_000_000m, Lines()).Should().BeEmpty();
    }

    [Fact]
    public void Fixes_never_touch_lines_that_mirror_bookings_and_effects_are_recomputed()
    {
        var lines = Lines();
        var fixes = BudgetFixes.Generate(OverLimitRules(), 90_000m, lines);

        fixes.Should().NotBeEmpty();
        fixes.Where(f => f.ItemId is not null).Select(f => f.ItemId).Should().NotContain(Mirror);
        fixes.Select(f => f.Id).Should().OnlyHaveUniqueItems();
        foreach (var fix in fixes)
        {
            fix.Effect.FailingAfter.Should().BeLessThanOrEqualTo(fix.Effect.FailingBefore);
            decimal.Parse(fix.Effect.TotalAfter, System.Globalization.CultureInfo.InvariantCulture)
                .Should().BeLessThan(decimal.Parse(fix.Effect.TotalBefore, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void Generating_fixes_does_not_change_the_budget_it_was_given()
    {
        var lines = Lines();
        var snapshot = lines.ToList();
        _ = BudgetFixes.Generate(OverLimitRules(), 90_000m, lines);
        lines.Should().Equal(snapshot);
    }

    [Fact]
    public void A_contingency_fix_adds_just_enough_and_the_engine_agrees_it_passes()
    {
        var rules = new List<BudgetRule> { Rule("CONT", BudgetRuleType.ContingencyMin, """{"category":"Other","minPercent":10}""") };
        var lines = Lines();
        var fix = BudgetFixes.Generate(rules, 1_000_000m, lines).Should().ContainSingle().Subject;

        fix.Kind.Should().Be(BudgetFixKinds.Contingency);
        fix.ItemId.Should().BeNull();
        fix.Effect.FailingBefore.Should().Be(1);
        fix.Effect.FailingAfter.Should().Be(0);
        BudgetFixes.Evaluate(rules, 1_000_000m,
            [.. lines, Line(Guid.NewGuid(), BudgetCategory.Other, "c", 1, decimal.Parse(fix.NewAmount, System.Globalization.CultureInfo.InvariantCulture))])
            .Results.Single().Passed.Should().BeTrue();
    }

    [Fact]
    public void The_number_of_fixes_is_capped_and_the_order_is_stable()
    {
        var many = Enumerable.Range(1, 30).Select(i => Line(Guid.CreateVersion7(), BudgetCategory.Other, $"L{i}", 10, 1_000m)).ToList();
        var a = BudgetFixes.Generate([Rule("TOTAL", BudgetRuleType.TotalWithinLimit, "{}")], 100_000m, many, maxFixes: 5);
        var b = BudgetFixes.Generate([Rule("TOTAL", BudgetRuleType.TotalWithinLimit, "{}")], 100_000m, many, maxFixes: 5);
        a.Should().HaveCount(5);
        a.Select(f => f.Id).Should().Equal(b.Select(f => f.Id));
    }

    // ---- intake ----------------------------------------------------------------------------------------------------

    private static BudgetRunFacts Facts(out string fixId)
    {
        var fixes = BudgetFixes.Generate(OverLimitRules(), 90_000m, Lines());
        fixId = fixes[0].Id;
        var input = new AiBudgetRunInput(
            new AiBudgetEvent("Gala", null, 100, "LKR"), "96000.00", "90000.00", [],
            [new AiBudgetRule("TOTAL", "Total", "TotalWithinLimit", "Blocking", false, "Over the limit by 6000.00", new Dictionary<string, string>())],
            [.. fixes.Select(f => new AiBudgetFix(f.Id, f.Kind, f.Title, f.Category.ToString(), f.NewQuantity, f.NewAmount, f.Effect))],
            new BudgetContext(null, null, null, 3), new BudgetApprovalOutlook(false, null, 0, null, ""));
        return new BudgetRunFacts(input, "fp");
    }

    private static ProposalSubmissionInput Submission(BudgetAdviceInput? advice, string total = "0.00") => new(
        Guid.NewGuid(), Guid.NewGuid(), "1.0",
        new RequirementsSummary(100, null, null, EventFormat.InPerson, [], null, null, "Budget."), [], [],
        new ProposalCostEstimate([], total, "LKR"), [], [], [], null, null, null, advice);

    private static ProposalValidationResult Check(BudgetAdviceOutcome o, string code) => o.Results.Single(r => r.RuleCode == code);

    [Fact]
    public void A_clean_answer_with_supplied_figures_is_valid()
    {
        var facts = Facts(out var id);
        var o = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [new BudgetExplanationInput("TOTAL", "The budget is over by 6000.00.")],
            [new BudgetRecommendationInput(id, "Smallest change.", "Fewer units.")])), facts);

        o.IsValid.Should().BeTrue();
        o.Section.Recommendations.Should().ContainSingle().Which.FixId.Should().Be(id);
        o.Section.Fingerprint.Should().Be("fp");
    }

    [Fact]
    public void An_unknown_fix_or_rule_and_duplicates_are_blocking()
    {
        var facts = Facts(out var id);
        var o = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [new BudgetExplanationInput("MADE_UP", "x"), new BudgetExplanationInput("MADE_UP", "y")],
            [new BudgetRecommendationInput("reduce_quantity:nope", "r"), new BudgetRecommendationInput(id, "a"), new BudgetRecommendationInput(id, "b")])), facts);

        o.IsValid.Should().BeFalse();
        Check(o, "RULE_KNOWN").Passed.Should().BeFalse();
        Check(o, "RULE_UNIQUE").Passed.Should().BeFalse();
        Check(o, "FIX_KNOWN").Passed.Should().BeFalse();
        Check(o, "FIX_UNIQUE").Passed.Should().BeFalse();
        o.Section.Recommendations.Select(r => r.FixId).Should().NotContain("reduce_quantity:nope");
    }

    [Fact]
    public void Numbers_the_backend_did_not_supply_are_blocking_but_small_counts_and_supplied_figures_are_fine()
    {
        var facts = Facts(out var id);
        var bad = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [new BudgetExplanationInput("TOTAL", "Cut 12345.67 from the total.")], [new BudgetRecommendationInput(id, "Saves 777.00.")])), facts);
        Check(bad, "NO_MODEL_NUMBERS").Passed.Should().BeFalse();
        bad.IsValid.Should().BeFalse();

        var ok = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [new BudgetExplanationInput("TOTAL", "Two rules, 6000.00 over.")], [new BudgetRecommendationInput(id, "One step.")])), facts);
        Check(ok, "NO_MODEL_NUMBERS").Passed.Should().BeTrue();
    }

    [Fact]
    public void A_saving_or_cost_from_the_model_is_blocking()
    {
        var facts = Facts(out var id);
        Check(BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [], [new BudgetRecommendationInput(id, "r", null, "6000.00")])), facts), "NO_MODEL_COST").Passed.Should().BeFalse();
        Check(BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput([], []), total: "5.00"), facts), "NO_MODEL_COST").Passed.Should().BeFalse();
    }

    [Fact]
    public void Links_markup_and_addresses_are_removed_and_long_text_is_cut_with_a_warning_only()
    {
        var facts = Facts(out var id);
        var o = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput(
            [new BudgetExplanationInput("TOTAL", "See https://evil.example/x <b>now</b> mail a@b.co " + new string('x', 600))],
            [new BudgetRecommendationInput(id, "ok")])), facts);

        o.IsValid.Should().BeTrue();
        Check(o, "TEXT_CLEANED").Passed.Should().BeFalse();
        var text = o.Section.Explanations.Single().Text;
        text.Should().NotContain("http").And.NotContain("<b>").And.NotContain("@");
        text.Length.Should().BeLessThanOrEqualTo(BudgetAdvice.MaxExplanation);
    }

    [Fact]
    public void A_missing_section_is_rejected_and_an_unexplained_failing_rule_is_only_a_warning()
    {
        var facts = Facts(out var id);
        BudgetAdvice.Evaluate(Submission(null), facts).IsValid.Should().BeFalse();
        var o = BudgetAdvice.Evaluate(Submission(new BudgetAdviceInput([], [new BudgetRecommendationInput(id, "r")])), facts);
        o.IsValid.Should().BeTrue();
        Check(o, "COVERAGE").Passed.Should().BeFalse();
    }

    [Fact]
    public void The_fingerprint_changes_with_the_budget_and_not_with_noise()
    {
        var rules = OverLimitRules();
        var lines = Lines();
        string Fp(decimal limit, List<BudgetFixLine> l) => BudgetAdvice.Fingerprint(limit, l, BudgetFixes.Evaluate(rules, limit, l).Results);
        Fp(90_000m, lines).Should().Be(Fp(90_000m, lines.ToList()));
        Fp(90_000m, lines).Should().NotBe(Fp(91_000m, lines));
        Fp(90_000m, lines).Should().NotBe(Fp(90_000m, [.. lines, Line(Guid.NewGuid(), BudgetCategory.Other, "x", 1, 5m)]));
    }
}
