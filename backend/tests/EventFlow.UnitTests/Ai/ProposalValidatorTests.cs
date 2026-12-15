using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Ai;
using FluentAssertions;

namespace EventFlow.UnitTests.Ai;

/// <summary>Each deterministic rule of a planning proposal, passing and failing.</summary>
public class ProposalValidatorTests
{
    private static readonly DateTime Start = new(2027, 6, 12, 4, 0, 0, DateTimeKind.Utc);
    private static readonly ProposalFacts Facts = new(Start, Start.AddHours(4), 80, 100_000m, "LKR", 10m);

    private static PlanningSection Plan() => new(
        [new PlanAgendaItem("Welcome", 0, 30, null), new PlanAgendaItem("Main", 30, 210, "Two sets.")],
        [new PlanTask("Confirm the hall", 30, "High")],
        new PlanVenueCriteria(100, ["Stage"], [], null),
        [new PlanEquipmentNeed("Microphones", 4, null)],
        new PlanBudgetOutline([new PlanBudgetLine(BudgetCategory.Venue, "Hall", "60000.00"), new PlanBudgetLine(BudgetCategory.Catering, "Food", "30000.00")],
            "90000.00", "LKR"),
        ["Demo numbers."]);

    private static ProposalSubmissionInput Proposal(PlanningSection? plan, string summary = "A short summary.")
    {
        var window = new TimeWindowDto(Start, Start.AddHours(4));
        return new ProposalSubmissionInput(Guid.NewGuid(), Guid.NewGuid(), "1.0",
            new RequirementsSummary(80, window, 4m, EventFormat.InPerson, [], null, null, summary), [], [],
            new ProposalCostEstimate([], "0.00", "LKR"), [], [], [], plan);
    }

    private static IReadOnlyList<ProposalValidationResult> Run(PlanningSection? plan, ProposalFacts? facts = null, string summary = "A short summary.") =>
        ProposalValidator.Validate(Proposal(plan, summary), facts ?? Facts);

    private static string[] Failed(IReadOnlyList<ProposalValidationResult> results) =>
        [.. results.Where(r => !r.Passed).Select(r => r.RuleCode)];

    [Fact]
    public void A_good_plan_passes_every_rule()
    {
        var results = Run(Plan());

        Failed(results).Should().BeEmpty();
        ProposalValidator.IsValid(results).Should().BeTrue();
        results.Select(r => r.RuleCode).Should().Equal(
            "PLAN_PRESENT", "PLAN_SHAPE", "TEXT_LIMITS", "NO_LINKS", "AGENDA_WITHIN_EVENT", "TASK_TIMING", "QUANTITY_BOUNDS",
            "CAPACITY_BOUNDS", "CURRENCY", "AMOUNTS", "BUDGET_SUM", "BUDGET_LIMIT");
    }

    [Fact]
    public void A_missing_plan_is_a_warning_not_a_block()
    {
        var results = Run(null);

        Failed(results).Should().Equal("PLAN_PRESENT");
        results.Single().Severity.Should().Be(ValidationSeverity.Warning);
        ProposalValidator.IsValid(results).Should().BeTrue();
    }

    public static TheoryData<string, Func<PlanningSection, PlanningSection>> Breaks() => new()
    {
        { "PLAN_SHAPE", p => p with { Agenda = [.. Enumerable.Range(0, 41).Select(i => new PlanAgendaItem("x", i, 5, null))] } },
        { "TEXT_LIMITS", p => p with { Tasks = [new PlanTask(new string('x', 121), 3, "Low")] } },
        { "TEXT_LIMITS", p => p with { Assumptions = [" "] } },
        { "NO_LINKS", p => p with { Assumptions = ["See https://evil.example/pay"] } },
        { "NO_LINKS", p => p with { Assumptions = ["Mail boss@evil.example"] } },
        { "NO_LINKS", p => p with { Tasks = [new PlanTask("[click](http://x.y)", 3, "Low")] } },
        { "NO_LINKS", p => p with { Assumptions = ["<script>alert(1)</script>"] } },
        { "AGENDA_WITHIN_EVENT", p => p with { Agenda = [new PlanAgendaItem("Late", 200, 60, null)] } },
        { "AGENDA_WITHIN_EVENT", p => p with { Agenda = [new PlanAgendaItem("Early", -1, 30, null)] } },
        { "TASK_TIMING", p => p with { Tasks = [new PlanTask("Far", 366, "Low")] } },
        { "TASK_TIMING", p => p with { Tasks = [new PlanTask("Late", -1, "Low")] } },
        { "TASK_TIMING", p => p with { Tasks = [new PlanTask("Odd", 3, "Urgent")] } },
        { "QUANTITY_BOUNDS", p => p with { EquipmentNeeds = [new PlanEquipmentNeed("Chairs", 161, null)] } },
        { "QUANTITY_BOUNDS", p => p with { EquipmentNeeds = [new PlanEquipmentNeed("Chairs", -1, null)] } },
        { "CAPACITY_BOUNDS", p => p with { VenueCriteria = p.VenueCriteria with { MinCapacity = 79 } } },
        { "CAPACITY_BOUNDS", p => p with { VenueCriteria = p.VenueCriteria with { MinCapacity = 291 } } },
        { "CURRENCY", p => p with { BudgetOutline = p.BudgetOutline with { Currency = "USD" } } },
        { "AMOUNTS", p => p with { BudgetOutline = p.BudgetOutline with { Total = "12.345" } } },
        { "BUDGET_SUM", p => p with { BudgetOutline = p.BudgetOutline with { Total = "90000.01" } } },
        { "BUDGET_LIMIT", p => p with { BudgetOutline = new PlanBudgetOutline([new PlanBudgetLine(BudgetCategory.Venue, "Hall", "110001.00")], "110001.00", "LKR") } },
    };

    [Theory]
    [MemberData(nameof(Breaks))]
    public void Each_rule_fails_when_its_condition_is_broken(string rule, Func<PlanningSection, PlanningSection> tweak)
    {
        var results = Run(tweak(Plan()));

        Failed(results).Should().Contain(rule);
        ProposalValidator.IsValid(results).Should().BeFalse();
        results.Where(r => !r.Passed).Select(r => r.Message).Should().OnlyContain(m => !m.Contains("evil") && !m.Contains("script"),
            "the reasons never quote the proposal's text");
    }

    [Fact]
    public void The_budget_limit_allows_the_tolerance_and_no_limit_means_no_comparison()
    {
        var within = Plan() with { BudgetOutline = new PlanBudgetOutline([new PlanBudgetLine(BudgetCategory.Venue, "Hall", "110000.00")], "110000.00", "LKR") };

        Failed(Run(within)).Should().BeEmpty("10% above the limit is within the tolerance");
        Failed(Run(Plan() with { BudgetOutline = Plan().BudgetOutline with { Total = "110000.00" } },
            Facts with { BudgetLimit = null })).Should().Contain("BUDGET_SUM");
        Failed(Run(within, Facts with { BudgetLimit = null })).Should().BeEmpty();
        Failed(Run(within, Facts with { TolerancePercent = 0 })).Should().Contain("BUDGET_LIMIT");
    }

    [Fact]
    public void An_event_without_dates_skips_the_agenda_comparison_and_says_so()
    {
        var results = Run(Plan() with { Agenda = [new PlanAgendaItem("Very late", 5000, 60, null)] }, Facts with { EventStart = null, EventEnd = null });

        Failed(results).Should().BeEmpty();
        results.Single(r => r.RuleCode == "AGENDA_WITHIN_EVENT").Message.Should().Contain("no dates");
    }

    [Fact]
    public void The_summary_is_checked_for_links_too()
    {
        Failed(Run(Plan(), summary: "Visit www.evil.example")).Should().Contain("NO_LINKS");
    }
}
