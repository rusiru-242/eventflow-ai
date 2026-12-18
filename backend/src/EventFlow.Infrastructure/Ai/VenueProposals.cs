using System.Text.RegularExpressions;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Infrastructure.Ai;

/// <summary>A venue as it is now: the facts the backend reads fresh when a proposal comes in.</summary>
public sealed record LiveVenue(
    Guid VenueId, bool IsActive, string Name, string City, int Capacity, IReadOnlyList<string> FeatureCodes, PriceEstimate Price);

public sealed record VenueProposalOutcome(VenueShortlistSection Section, IReadOnlyList<ProposalValidationResult> Results)
{
    public bool IsValid => Results.All(r => r.Passed || r.Severity != ValidationSeverity.Blocking);
}

/// <summary>
/// The backend's side of a venue proposal. The model sent soft-fit scores for venue ids; everything else is rebuilt
/// here from the run's candidate set and from the venues as they are now. The model cannot add a venue, set a price,
/// state availability or supply a cost, and it can move a venue by at most <see cref="VenueScoring.ModelWeightPercent"/>
/// points (see <see cref="VenueScoring.Final"/>). Pure: no database, so the rules are unit-tested.
/// </summary>
public static partial class VenueProposals
{
    public const int MaxReason = 300;
    public const int MaxCaveat = 200;
    public const int MaxCaveats = 5;
    public const int MaxNote = 300;

    public static VenueProposalOutcome Evaluate(
        ProposalSubmissionInput input, IReadOnlyList<VenueShortlistEntry> candidates, TimeWindowDto window,
        VenueShortlistFilters filters, IReadOnlyDictionary<Guid, LiveVenue> live, IReadOnlySet<Guid> free, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(candidates);
        var results = new List<ProposalValidationResult>();
        void Rule(string code, bool passed, string ok, string failed, ValidationSeverity severity = ValidationSeverity.Blocking) =>
            results.Add(new ProposalValidationResult(code, severity, passed, passed ? ok : failed));

        var scores = input.VenueShortlist?.Scores ?? [];
        var known = candidates.ToDictionary(c => c.VenueId);
        Rule("SHORTLIST_PRESENT", input.VenueShortlist is not null, "The proposal has a venue shortlist.",
            "The proposal has no venue shortlist.");
        Rule("NO_MODEL_COST",
            input.VenueOptions.Count == 0 && input.CostEstimate.Lines.Count == 0 && IsZero(input.CostEstimate.Total) &&
            scores.All(s => s.EstimatedCost is null),
            "No cost or price came from the model.", "A cost or a venue price came from the model. The backend computes them.");
        Rule("ENTRY_COUNT", scores.Count <= Math.Min(maxEntries, candidates.Count),
            "The shortlist is within its size limit.", $"At most {Math.Min(maxEntries, candidates.Count)} venues may be scored.");
        Rule("UNKNOWN_VENUE", scores.All(s => known.ContainsKey(s.VenueId)),
            "Every venue is in this run's candidate list.", "A venue is not in this run's candidate list.");
        Rule("DUPLICATE_VENUE", scores.Select(s => s.VenueId).Distinct().Count() == scores.Count,
            "No venue is scored twice.", "A venue is scored more than once.");
        Rule("SOFT_FIT_RANGE", scores.All(s => s.SoftFit is >= 0m and <= VenueScoring.MaxSoftFit),
            "Every soft-fit score is between 0 and 5.", "A soft-fit score is outside 0 to 5.");
        Rule("TEXT_LIMITS",
            scores.All(s => s.Reason is { Length: > 0 and <= MaxReason } && Caveats(s).Count <= MaxCaveats &&
                            Caveats(s).All(c => c is { Length: > 0 and <= MaxCaveat })) &&
            (input.VenueShortlist?.Note is null || input.VenueShortlist.Note.Length <= MaxNote),
            "Reasons, caveats and the note are within their limits.",
            $"A reason (1 to {MaxReason} characters), a caveat (up to {MaxCaveat}, at most {MaxCaveats}) or the note is too long or empty.");
        Rule("NO_LINKS", scores.All(s => Clean(s.Reason) && Caveats(s).All(Clean)) && Clean(input.VenueShortlist?.Note),
            "No links, e-mail addresses or markup.", "A reason, caveat or the note contains a link, an e-mail address or markup.");

        var referenced = scores.Where(s => known.ContainsKey(s.VenueId)).Select(s => s.VenueId).Distinct().ToList();
        Rule("VENUE_ACTIVE", referenced.All(id => live.TryGetValue(id, out var v) && v.IsActive),
            "Every scored venue is still active.", "A scored venue is no longer active.");
        Rule("VENUE_AVAILABLE", referenced.All(free.Contains),
            "Every scored venue is still free for the window.", "A scored venue is no longer free for the window.");

        // Entries: every candidate that is still active and free, with the backend's own facts, in the backend's order.
        var byScore = scores.Where(s => known.ContainsKey(s.VenueId)).GroupBy(s => s.VenueId).ToDictionary(g => g.Key, g => g.First());
        var ranked = new List<(VenueShortlistEntry Entry, decimal Score)>();
        var dropped = 0;
        foreach (var c in candidates)
        {
            if (!live.TryGetValue(c.VenueId, out var now) || !now.IsActive || !free.Contains(c.VenueId))
            {
                dropped++;
                continue;
            }

            byScore.TryGetValue(c.VenueId, out var model);
            var soft = model is null ? (decimal?)null : Math.Clamp(model.SoftFit, 0m, VenueScoring.MaxSoftFit);
            var score = VenueScoring.Final(c.Fit.Total, soft);
            ranked.Add((c with
            {
                Name = now.Name, City = now.City, Capacity = now.Capacity, FeatureCodes = now.FeatureCodes, Price = now.Price,
                Score = score, ModelSoftFit = soft, Reason = model?.Reason?.Trim(), Caveats = [.. Caveats(model).Select(x => x.Trim())],
                Availability = VenueAvailabilityStates.Available,
            }, score));
        }

        var ordered = VenueScoring.Order(ranked, r => r.Score,
                r => new VenueTieBreak(r.Entry.VenueId, r.Entry.Name, r.Entry.Capacity, PriceValue(r.Entry.Price)))
            .Take(maxEntries).Select((r, i) => r.Entry with { Rank = i + 1 }).ToList();

        var unscored = candidates.Count(c => !byScore.ContainsKey(c.VenueId));
        if (unscored > 0)
        {
            Rule("COVERAGE", false, "", $"{unscored} venue(s) were not scored by the model and keep a neutral soft fit.",
                ValidationSeverity.Warning);
        }

        if (dropped > 0)
        {
            Rule("DROPPED_UNAVAILABLE", false, "", $"{dropped} candidate(s) are no longer active or free and were left out.",
                ValidationSeverity.Info);
        }

        var note = input.VenueShortlist?.Note?.Trim();
        return new VenueProposalOutcome(
            new VenueShortlistSection(ShortlistProvenance.AiAssisted, window, ordered, string.IsNullOrEmpty(note) ? null : note, filters), results);
    }

    private static IReadOnlyList<string> Caveats(VenueScoreInput? s) => s?.Caveats ?? [];

    private static bool IsZero(string? total) => Money.TryParse(total, out var value) && value == 0m;

    private static decimal PriceValue(PriceEstimate price) => Money.TryParse(price.Amount, out var value) ? value : 0m;

    private static bool Clean(string? text) => text is null || !Unsafe().IsMatch(text);

    [GeneratedRegex(@"(?i)https?://|www\.|[^\s@<>]+@[^\s@<>]+\.[a-z]{2,}|[<>]|\]\(|\b[a-z0-9-]+\.(?:com|net|org|io|lk|info|biz)\b", RegexOptions.None, 100)]
    private static partial Regex Unsafe();
}
