using System.Text.RegularExpressions;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Ai;

/// <summary>What the rules compare a proposal with. Taken from the database, never from the proposal.</summary>
public sealed record ProposalFacts(
    DateTime? EventStart, DateTime? EventEnd, int ExpectedAttendance, decimal? BudgetLimit, string Currency, decimal TolerancePercent);

/// <summary>
/// The deterministic checks of a planning proposal, one result per rule. A failed <see cref="ValidationSeverity.Blocking"/>
/// rule makes the proposal Invalid: it is kept and shown with the reasons, and never applied. The messages are ours and
/// quote nothing the model wrote.
/// </summary>
public static partial class ProposalValidator
{
    public const int MaxTitle = 120;
    public const int MaxSentence = 300;
    public const int MaxShort = 80;
    public const int MaxSummary = 500;
    public const int MaxEquipmentQuantity = 10_000;
    public const int MaxEventMinutes = 60 * 24 * 14;

    public static readonly IReadOnlyList<string> Priorities = ["Low", "Medium", "High"];

    public static IReadOnlyList<ProposalValidationResult> Validate(ProposalSubmissionInput p, ProposalFacts facts)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(facts);
        var results = new List<ProposalValidationResult>();
        void Rule(string code, ValidationSeverity severity, bool passed, string ok, string failed) =>
            results.Add(new ProposalValidationResult(code, severity, passed, passed ? ok : failed));

        var plan = p.Plan;
        Rule("PLAN_PRESENT", ValidationSeverity.Warning, plan is not null, "The proposal has a planning section.",
            "The proposal has no planning section, so there is nothing to apply.");
        if (plan is null)
        {
            return results;
        }

        var shapeOk = plan.Agenda is { Count: <= 40 } && plan.Agenda.All(x => x is not null) &&
                      plan.Tasks is { Count: <= 40 } && plan.Tasks.All(x => x is not null) &&
                      plan.EquipmentNeeds is { Count: <= 30 } && plan.EquipmentNeeds.All(x => x is not null) &&
                      plan.Assumptions is { Count: <= 10 } && plan.Assumptions.All(x => x is not null) &&
                      plan.VenueCriteria is { RequiredFeatures.Count: <= 20, PreferredFeatures.Count: <= 20 } &&
                      plan.BudgetOutline is { Lines.Count: <= 20 } && plan.BudgetOutline.Lines.All(x => x is not null);
        Rule("PLAN_SHAPE", ValidationSeverity.Blocking, shapeOk, "Every section is present and within its size limit.",
            "A section is missing, empty of structure or larger than allowed.");
        if (!shapeOk)
        {
            return results;
        }

        var texts = Texts(p, plan).ToList();
        Rule("TEXT_LIMITS", ValidationSeverity.Blocking, texts.All(t => !string.IsNullOrWhiteSpace(t.Value) && t.Value.Length <= t.Limit),
            "Every text is present and within its length limit.", "A text is empty or longer than its limit.");
        Rule("NO_LINKS", ValidationSeverity.Blocking, texts.All(t => !LinkOrMarkup().IsMatch(t.Value ?? "")),
            "No text contains a link, an e-mail address or markup.", "A text contains a link, an e-mail address or markup.");

        var minutes = facts.EventStart is { } s && facts.EventEnd is { } e && e > s
            ? Math.Min((int)(e - s).TotalMinutes, MaxEventMinutes)
            : (int?)null;
        var agendaOk = plan.Agenda.All(a => a.StartOffsetMinutes >= 0 && a.DurationMinutes > 0 &&
                                            (minutes is null || ((long)a.StartOffsetMinutes) + a.DurationMinutes <= minutes));
        Rule("AGENDA_WITHIN_EVENT", ValidationSeverity.Blocking, agendaOk,
            minutes is null ? "The event has no dates yet, so the agenda timing was not compared with them."
                : "Every agenda item starts and ends inside the event.",
            "An agenda item starts before or ends after the event.");

        Rule("TASK_TIMING", ValidationSeverity.Blocking,
            plan.Tasks.All(t => t.DueDaysBeforeEvent is >= 0 and <= 365 && Priorities.Contains(t.Priority)),
            "Every task is due between the event day and a year before it, with a known priority.",
            "A task is due outside 0 to 365 days before the event or has an unknown priority.");

        var attendance = facts.ExpectedAttendance;
        var maxQuantity = Math.Min(MaxEquipmentQuantity, Math.Max(100, attendance * 2));
        Rule("QUANTITY_BOUNDS", ValidationSeverity.Blocking, plan.EquipmentNeeds.All(n => n.Quantity >= 0 && n.Quantity <= maxQuantity),
            "Every equipment quantity is within bounds.", $"An equipment quantity is negative or above {maxQuantity}.");

        var capacity = plan.VenueCriteria.MinCapacity;
        var maxCapacity = Math.Max(attendance * 3, attendance + 50);
        Rule("CAPACITY_BOUNDS", ValidationSeverity.Blocking, capacity >= attendance && capacity <= maxCapacity,
            "The venue capacity fits the expected attendance.",
            $"The venue capacity must be between {attendance} and {maxCapacity}.");

        var outline = plan.BudgetOutline;
        Rule("CURRENCY", ValidationSeverity.Blocking, string.Equals(outline.Currency, facts.Currency, StringComparison.Ordinal),
            $"The budget outline is in {facts.Currency}.", $"The budget outline must be in {facts.Currency}.");

        var amountsOk = Money.TryParse(outline.Total, out var total);
        var sum = 0m;
        foreach (var line in outline.Lines)
        {
            var ok = Money.TryParse(line.Amount, out var amount) && Enum.IsDefined(line.Category);
            amountsOk &= ok;
            sum += ok ? amount : 0m;
        }

        Rule("AMOUNTS", ValidationSeverity.Blocking, amountsOk, "Every amount is a 2-decimal number.",
            "An amount is not a 2-decimal number or a category is unknown.");
        Rule("BUDGET_SUM", ValidationSeverity.Blocking, amountsOk && total == sum, "The total equals the sum of the lines.",
            "The budget total does not equal the sum of its lines.");
        var allowed = facts.BudgetLimit is { } limit ? limit * (1 + (facts.TolerancePercent / 100m)) : (decimal?)null;
        Rule("BUDGET_LIMIT", ValidationSeverity.Blocking, allowed is null || (amountsOk && total <= allowed),
            allowed is null ? "No budget limit was given, so none was compared." : "The budget outline is within the limit.",
            $"The budget outline is above the limit of {Money.Format(facts.BudgetLimit ?? 0m)} plus {facts.TolerancePercent:0.#}% tolerance.");
        return results;
    }

    public static bool IsValid(IEnumerable<ProposalValidationResult> results) =>
        results.All(r => r.Passed || r.Severity != ValidationSeverity.Blocking);

    private static IEnumerable<(string? Value, int Limit)> Texts(ProposalSubmissionInput p, PlanningSection plan)
    {
        yield return (p.Requirements.Summary, MaxSummary);
        foreach (var a in plan.Agenda)
        {
            yield return (a.Title, MaxTitle);
            if (a.Description is not null)
            {
                yield return (a.Description, MaxSentence);
            }
        }

        foreach (var t in plan.Tasks)
        {
            yield return (t.Title, MaxTitle);
        }

        foreach (var f in plan.VenueCriteria.RequiredFeatures.Concat(plan.VenueCriteria.PreferredFeatures))
        {
            yield return (f, MaxShort);
        }

        if (plan.VenueCriteria.Notes is not null)
        {
            yield return (plan.VenueCriteria.Notes, MaxSentence);
        }

        foreach (var n in plan.EquipmentNeeds)
        {
            yield return (n.Category, MaxShort);
            if (n.Notes is not null)
            {
                yield return (n.Notes, MaxSentence);
            }
        }

        foreach (var l in plan.BudgetOutline.Lines)
        {
            yield return (l.Description, MaxTitle);
        }

        foreach (var a in plan.Assumptions)
        {
            yield return (a, MaxSentence);
        }
    }

    [GeneratedRegex(@"https?://|ftp://|www\.|<\s*[a-zA-Z/!]|\]\(|[^\s@]+@[^\s@]+\.[A-Za-z]{2,}", RegexOptions.IgnoreCase, 200)]
    private static partial Regex LinkOrMarkup();
}
