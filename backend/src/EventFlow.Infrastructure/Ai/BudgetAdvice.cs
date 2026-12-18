using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Ai;

public sealed record BudgetAdviceOutcome(BudgetAdviceSection Section, IReadOnlyList<ProposalValidationResult> Results)
{
    public bool IsValid => Results.All(r => r.Passed || r.Severity != ValidationSeverity.Blocking);
}

/// <summary>
/// The deterministic text of the budget check: what a rule result means, why a fix is ranked where it is, and the
/// validation of what the model sent back. The rule engine decides compliance; nothing here can change a verdict.
/// </summary>
public static partial class BudgetAdvice
{
    public const int MaxExplanation = 400;
    public const int MaxReason = 300;
    public const int MaxTradeOff = 200;
    public const int MaxRisk = 200;
    public const int MaxRisks = 5;
    public const int MaxNote = 300;
    public const string Authority = "The deterministic rule results above are the only compliance verdict. AI text explains them; it cannot change them.";

    // ---- Templates -----------------------------------------------------------------------------------------------

    public static string Explain(RuleResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var blocking = r.Severity == RuleSeverity.Blocking;
        if (r.Passed)
        {
            return $"{r.RuleName}: passed. {r.Message}";
        }

        var consequence = blocking ? "This blocks submission for approval until it is fixed." : "This is a warning: it does not block submission, but reviewers will see it.";
        var action = r.RuleType switch
        {
            BudgetRuleType.TotalWithinLimit => "Lower the planned lines or ask for a higher limit before submitting.",
            BudgetRuleType.CategoryShareMax => "Shift spending out of that category or lower its lines.",
            BudgetRuleType.ItemAmountMax => "Reduce the quantity of the large line or split it.",
            BudgetRuleType.ContingencyMin => "Add a contingency line so the reserve reaches the minimum share.",
            _ => "Review the lines it names.",
        };
        return $"{r.RuleName}: not met. {r.Message} {consequence} {action}";
    }

    public static string Reason(BudgetFix fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        var e = fix.Effect;
        var fixes = e.RuleChanges.Count(c => !c.PassedBefore && c.PassedAfter);
        var breaks = e.RuleChanges.Count(c => c.PassedBefore && !c.PassedAfter);
        var parts = new List<string> { fixes == 1 ? "Makes 1 failing rule pass" : $"Makes {fixes.ToString(CultureInfo.InvariantCulture)} failing rules pass" };
        if (breaks > 0)
        {
            parts.Add($"but breaks {breaks.ToString(CultureInfo.InvariantCulture)} that pass now");
        }

        parts.Add($"and moves the total from {e.TotalBefore} to {e.TotalAfter}");
        return string.Join(", ", parts) + ".";
    }

    public static string TradeOff(BudgetFix fix) => fix.Kind switch
    {
        BudgetFixKinds.Contingency => "Raises the planned total; the limit still applies.",
        _ => "Lowers what is planned for that line: check that the event still has what it needs.",
    };

    // ---- Fingerprint (the figures the advice was written for) ------------------------------------------------------

    public static string Fingerprint(decimal limit, IReadOnlyList<BudgetFixLine> lines, IEnumerable<RuleResult> results)
    {
        var sb = new StringBuilder();
        sb.Append(Money.Format(limit));
        foreach (var l in lines.OrderBy(l => l.Id))
        {
            sb.Append('|').Append(l.Id.ToString("N")).Append(':').Append(Money.Format(l.Amount));
        }

        foreach (var r in results.OrderBy(r => r.RuleCode, StringComparer.Ordinal))
        {
            sb.Append('|').Append(r.RuleCode).Append(r.Passed ? '+' : '-');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..24].ToLowerInvariant();
    }

    // ---- Intake validation ----------------------------------------------------------------------------------------

    /// <summary>
    /// Checks what the model sent against the run's closed sets. Blocking: advice present; no cost from the model; no figure
    /// from the model (a number field, or a number in the text that the backend did not supply); rule codes and fix ids
    /// from the run, once each; counts. Text is cleaned (links, e-mail addresses and markup removed) and cut to its limits,
    /// reported as warnings. Every figure shown later is read from the live budget, never from this section.
    /// </summary>
    public static BudgetAdviceOutcome Evaluate(ProposalSubmissionInput input, BudgetRunFacts facts)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(facts);
        var results = new List<ProposalValidationResult>();
        void Rule(string code, bool passed, string ok, string failed, ValidationSeverity severity = ValidationSeverity.Blocking) =>
            results.Add(new ProposalValidationResult(code, severity, passed, passed ? ok : failed));

        var advice = input.BudgetAdvice;
        var explanations = advice?.Explanations ?? [];
        var recommendations = advice?.Recommendations ?? [];
        var ruleCodes = facts.Input.Rules.Select(r => r.Code).ToHashSet(StringComparer.Ordinal);
        var fixIds = facts.Input.Fixes.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);

        Rule("ADVICE_PRESENT", advice is not null, "The proposal has budget advice.", "The proposal has no budget advice.");
        Rule("NO_MODEL_COST",
            input.VenueOptions.Count == 0 && input.ResourcePlan.Count == 0 && input.CostEstimate.Lines.Count == 0 && IsZero(input.CostEstimate.Total) &&
            recommendations.All(r => r.EstimatedSaving is null),
            "No cost, saving or figure came from the model.", "A cost, a saving or another figure came from the model. The backend computes them.");

        var allowed = AllowedNumbers(facts);
        var texts = explanations.Select(e => e.Text).Concat(recommendations.SelectMany(r => new[] { r.Reason, r.TradeOff })).Concat(advice?.Risks ?? [])
            .Append(advice?.Note).Where(t => !string.IsNullOrEmpty(t)).Select(t => t!).ToList();
        var strangers = texts.SelectMany(Numbers).Where(n => !allowed.Contains(n) && !(n == decimal.Truncate(n) && n is >= 0 and <= 10)).Distinct().ToList();
        Rule("NO_MODEL_NUMBERS", strangers.Count == 0, "Every figure in the text is one the backend supplied.",
            "The text contains a figure the backend did not supply (" + string.Join(", ", strangers.Take(3).Select(n => n.ToString("0.##", CultureInfo.InvariantCulture))) + ").");

        Rule("RULE_KNOWN", explanations.All(e => ruleCodes.Contains(e.RuleCode)), "Every explained rule is one of the run's rules.",
            "An explanation is for a rule that is not in the run.");
        Rule("RULE_UNIQUE", explanations.Select(e => e.RuleCode).Distinct(StringComparer.Ordinal).Count() == explanations.Count,
            "Each rule is explained at most once.", "A rule is explained more than once.");
        Rule("FIX_KNOWN", recommendations.All(r => fixIds.Contains(r.FixId)), "Every recommended fix is one of the run's candidate fixes.",
            "A recommendation names a fix that is not in the run's candidate list.");
        Rule("FIX_UNIQUE", recommendations.Select(r => r.FixId).Distinct(StringComparer.Ordinal).Count() == recommendations.Count,
            "Each fix is recommended at most once.", "A fix is recommended more than once.");
        Rule("COUNTS", explanations.Count <= ruleCodes.Count && recommendations.Count <= fixIds.Count && (advice?.Risks?.Count ?? 0) <= MaxRisks,
            "The lists are within their size limits.", $"At most one explanation per rule, one recommendation per fix and {MaxRisks.ToString(CultureInfo.InvariantCulture)} risk notes.");
        Rule("TEXT_PRESENT", explanations.All(e => !string.IsNullOrWhiteSpace(e.Text)) && recommendations.All(r => !string.IsNullOrWhiteSpace(r.Reason)),
            "Explanations and reasons are not empty.", "An explanation or a reason is empty.");

        var cleaned = false;
        string Clean(string? text, int max)
        {
            var value = Scrub(text ?? "");
            cleaned |= value != (text ?? "").Trim() || value.Length > max;
            return value.Length <= max ? value : value[..max].TrimEnd();
        }

        var section = new BudgetAdviceSection(
            [.. explanations.Where(e => ruleCodes.Contains(e.RuleCode)).GroupBy(e => e.RuleCode).Select(g => g.First())
                .Select(e => new BudgetExplanationInput(e.RuleCode, Clean(e.Text, MaxExplanation)))],
            [.. recommendations.Where(r => fixIds.Contains(r.FixId)).GroupBy(r => r.FixId).Select(g => g.First())
                .Select(r => new BudgetRecommendationInput(r.FixId, Clean(r.Reason, MaxReason), r.TradeOff is null ? null : Clean(r.TradeOff, MaxTradeOff)))],
            [.. (advice?.Risks ?? []).Take(MaxRisks).Select(r => Clean(r, MaxRisk)).Where(r => r.Length > 0)],
            advice?.Note is null ? null : Clean(advice.Note, MaxNote), facts.Fingerprint);
        Rule("TEXT_CLEANED", !cleaned, "The text needed no cleaning.", "Links, e-mail addresses or markup were removed and long text was cut.",
            ValidationSeverity.Warning);
        var failing = facts.Input.Rules.Where(r => !r.Passed).Select(r => r.Code).ToList();
        Rule("COVERAGE", failing.All(c => section.Explanations.Any(e => e.RuleCode == c)), "Every failing rule is explained.",
            "Some failing rules have no AI explanation; a template explains them.", ValidationSeverity.Warning);
        return new BudgetAdviceOutcome(section, results);
    }

    /// <summary>Removes links, e-mail addresses and markup and collapses white space.</summary>
    public static string Scrub(string text)
    {
        var clean = Markup().Replace(text, " ");
        clean = Link().Replace(clean, "");
        clean = Email().Replace(clean, "");
        return Spaces().Replace(clean, " ").Trim();
    }

    private static HashSet<decimal> AllowedNumbers(BudgetRunFacts facts)
    {
        var json = JsonSerializer.Serialize(facts.Input, StoredProposal.Json);
        return [.. Numbers(json)];
    }

    private static IEnumerable<decimal> Numbers(string text)
    {
        foreach (Match m in Number().Matches(text))
        {
            if (decimal.TryParse(m.Value.Replace(",", "", StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            {
                yield return value;
            }
        }
    }

    private static bool IsZero(string? total) => Money.TryParse(total, out var v) && v == 0m;

    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?", RegexOptions.None, 100)]
    private static partial Regex Number();

    [GeneratedRegex("[<>]", RegexOptions.None, 100)]
    private static partial Regex Markup();

    [GeneratedRegex(@"(?i)\b(?:https?://|www\.)\S+", RegexOptions.None, 100)]
    private static partial Regex Link();

    [GeneratedRegex(@"[^\s@<>()]+@[^\s@<>()]+\.[^\s@<>().,]+", RegexOptions.None, 100)]
    private static partial Regex Email();

    [GeneratedRegex(@"\s+", RegexOptions.None, 100)]
    private static partial Regex Spaces();
}
