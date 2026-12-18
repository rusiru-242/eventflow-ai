using System.Text.RegularExpressions;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Common;

namespace EventFlow.Infrastructure.Ai;

public sealed record ResourceProposalOutcome(ResourceProposalSection Section, IReadOnlyList<ProposalValidationResult> Results)
{
    public bool IsValid => Results.All(r => r.Passed || r.Severity != ValidationSeverity.Blocking);
}

/// <summary>What a resource run was started with, kept with the run: the needs and the closed candidate set per need.</summary>
public sealed record ResourceRunFacts(
    AiResourceRunInput Input, IReadOnlyList<ResourceNeed> Needs, ResourceFilters Filters, string Currency);

/// <summary>
/// The backend's side of a resource proposal. The model sent choices (an item id and a quantity, a reason, caveats, a
/// substitution note) for the need lines of the run. Everything else is rebuilt here from the run's candidate set and the
/// catalog as it is now: facts, availability at the exact peak, prices and costs. The model cannot add an item, set a price
/// or a cost, or take a quantity outside the band (it is clamped, and that is reported). Pure: no database.
/// </summary>
public static partial class ResourceProposals
{
    public const int MaxReason = 300;
    public const int MaxCaveat = 200;
    public const int MaxCaveats = 5;
    public const int MaxNote = 300;

    public static ResourceProposalOutcome Evaluate(
        ProposalSubmissionInput input, ResourceRunFacts run, IReadOnlyDictionary<Guid, CatalogItem> live, ResourcePricing price,
        int maxItemsPerLine, int maxQuantity)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(price);
        var results = new List<ProposalValidationResult>();
        void Rule(string code, bool passed, string ok, string failed, ValidationSeverity severity = ValidationSeverity.Blocking) =>
            results.Add(new ProposalValidationResult(code, severity, passed, passed ? ok : failed));

        var section = input.ResourceProposal;
        var lines = section?.Lines ?? [];
        var choices = lines.SelectMany(l => l.Choices ?? []).ToList();
        var needs = run.Needs.ToDictionary(n => n.Key, StringComparer.Ordinal);
        var needData = run.Input.Needs.ToDictionary(n => n.Key, StringComparer.Ordinal);

        Rule("RESOURCES_PRESENT", section is not null, "The proposal has an equipment section.", "The proposal has no equipment section.");
        Rule("NO_MODEL_COST",
            input.VenueOptions.Count == 0 && input.ResourcePlan.Count == 0 && input.CostEstimate.Lines.Count == 0 &&
            Money.TryParse(input.CostEstimate.Total, out var total) && total == 0m && choices.All(c => c.EstimatedCost is null),
            "No cost or price came from the model.", "A cost or a price came from the model. The backend computes them.");
        Rule("UNKNOWN_NEED", lines.All(l => needs.ContainsKey(l.NeedKey ?? "")), "Every line is a need of this run.",
            "A line is not a need of this run.");
        Rule("DUPLICATE_NEED", lines.Select(l => l.NeedKey).Distinct(StringComparer.Ordinal).Count() == lines.Count,
            "No need appears twice.", "A need appears more than once.");
        Rule("UNKNOWN_ITEM",
            lines.All(l => !needData.TryGetValue(l.NeedKey ?? "", out var n) ||
                           (l.Choices ?? []).All(c => n.Candidates.Any(x => x.EquipmentId == c.EquipmentId))),
            "Every item is in the candidate list of its need.", "An item is not in the candidate list of its need.");
        Rule("DUPLICATE_ITEM", lines.All(l => (l.Choices ?? []).Select(c => c.EquipmentId).Distinct().Count() == (l.Choices ?? []).Count),
            "No item is chosen twice for one need.", "An item is chosen more than once for one need.");
        Rule("ITEM_COUNT", lines.All(l => (l.Choices ?? []).Count <= maxItemsPerLine),
            $"No need has more than {maxItemsPerLine} items.", $"A need has more than {maxItemsPerLine} items.");
        Rule("QUANTITY_RANGE", choices.All(c => c.Quantity >= 1 && c.Quantity <= maxQuantity),
            $"Every quantity is a whole number from 1 to {maxQuantity}.", $"A quantity is not between 1 and {maxQuantity}.");
        Rule("TEXT_LIMITS",
            choices.All(c => c.Reason is { Length: > 0 and <= MaxReason } && Caveats(c).Count <= MaxCaveats &&
                             Caveats(c).All(x => x is { Length: > 0 and <= MaxCaveat }) && (c.SubstitutionNote?.Length ?? 0) <= MaxCaveat) &&
            lines.All(l => (l.Note?.Length ?? 0) <= MaxNote) && (section?.Note?.Length ?? 0) <= MaxNote,
            "Reasons, caveats and notes are within their limits.",
            $"A reason (1 to {MaxReason} characters), a caveat (up to {MaxCaveat}, at most {MaxCaveats}), a substitution note or a note is too long or empty.");
        Rule("NO_LINKS",
            choices.All(c => Clean(c.Reason) && Caveats(c).All(Clean) && Clean(c.SubstitutionNote)) && lines.All(l => Clean(l.Note)) &&
            Clean(section?.Note), "No links, e-mail addresses or markup.", "A reason, caveat or note contains a link, an e-mail address or markup.");

        var known = choices.Where(c => live.ContainsKey(c.EquipmentId)).Select(c => c.EquipmentId).Distinct().ToList();
        Rule("ITEM_ACTIVE", known.All(id => live[id].IsActive), "Every chosen item is still active.", "A chosen item is no longer active.");

        var byNeed = lines.Where(l => l.NeedKey is not null && needs.ContainsKey(l.NeedKey)).GroupBy(l => l.NeedKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var built = new List<ResourceLine>();
        var clamped = 0;
        var filled = 0;
        foreach (var need in run.Needs)
        {
            var data = needData[need.Key];
            var candidates = data.Candidates.Select(c => live.TryGetValue(c.EquipmentId, out var l) ? l : null).OfType<CatalogItem>()
                .Where(c => c.IsActive).ToList();
            var baseline = data.BaselineQuantity;
            byNeed.TryGetValue(need.Key, out var modelLine);
            var valid = (modelLine?.Choices ?? [])
                .Where(c => c.Quantity >= 1 && c.Quantity <= maxQuantity && candidates.Any(x => x.Id == c.EquipmentId))
                .GroupBy(c => c.EquipmentId).Select(g => g.First()).Take(maxItemsPerLine).ToList();
            if (valid.Count == 0)
            {
                if (candidates.Count > 0)
                {
                    filled++;
                }

                built.Add(ResourceRules.BuildLine(need, candidates, baseline, data.Band, maxItemsPerLine, price, run.Currency));
                continue;
            }

            var (quantities, wasClamped) = ResourceRules.Clamp([.. valid.Select(c => c.Quantity)], data.Band);
            clamped += wasClamped ? 1 : 0;
            var items = new List<ResourceItem>();
            for (var i = 0; i < quantities.Count; i++)
            {
                var choice = valid[i];
                items.Add(ResourceRules.ItemOf(live[choice.EquipmentId], i + 1, quantities[i], price, choice.Reason?.Trim(),
                    [.. Caveats(choice).Select(x => x.Trim())],
                    string.IsNullOrWhiteSpace(choice.SubstitutionNote) ? null : choice.SubstitutionNote.Trim()));
            }

            var chosen = items.Select(i => i.EquipmentId).ToHashSet();
            var alternatives = candidates.Where(c => !chosen.Contains(c.Id)).Select(ResourceRules.AlternativeOf).ToList();
            var note = modelLine?.Note?.Trim();
            built.Add(ResourceRules.Assemble(need, baseline, data.Band, items, alternatives, string.IsNullOrEmpty(note) ? null : note));
        }

        if (clamped > 0)
        {
            Rule("QUANTITY_CLAMPED", false, "", $"{clamped} need(s) had quantities outside the allowed band and were brought into it.",
                ValidationSeverity.Warning);
        }

        if (filled > 0)
        {
            Rule("COVERAGE", false, "", $"{filled} need(s) were not answered by the model and keep the rule-based choice.",
                ValidationSeverity.Warning);
        }

        var missing = built.Sum(l => l.Shortage);
        if (missing > 0)
        {
            Rule("SHORTAGE", false, "", $"{missing} unit(s) are missing at the busiest moment of the window. Nothing is held.",
                ValidationSeverity.Info);
        }

        var note2 = section?.Note?.Trim();
        return new ResourceProposalOutcome(
            new ResourceProposalSection(ShortlistProvenance.AiAssisted, run.Input.Window, built, string.IsNullOrEmpty(note2) ? null : note2,
                run.Filters), results);
    }

    private static IReadOnlyList<string> Caveats(ResourceChoiceInput c) => c.Caveats ?? [];

    private static bool Clean(string? text) => text is null || !Unsafe().IsMatch(text);

    [GeneratedRegex(@"(?i)https?://|www\.|[^\s@<>]+@[^\s@<>]+\.[a-z]{2,}|[<>]|\]\(|\b[a-z0-9-]+\.(?:com|net|org|io|lk|info|biz)\b", RegexOptions.None, 100)]
    private static partial Regex Unsafe();
}
