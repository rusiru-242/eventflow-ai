using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

/// <summary>The outcome of the deterministic search: who passed, in order, and why the others did not.</summary>
public sealed record CandidateSearch(
    Guid EventId, DateTime From, DateTime To, int Attendees, string Currency, decimal? PriceCeiling,
    IReadOnlyList<VenueShortlistEntry> Entries, IReadOnlyList<AiVenueCandidate> ForModel, VenueExclusions Exclusions,
    VenueShortlistFilters Filters);

/// <summary>
/// The rule-based venue search (no AI). Hard filters: the venue is active and not deleted, free for the window
/// (including setup and teardown) by the existing availability definition, in the platform currency, at least as large as
/// the crowd and not oversized, and, where the event has a budget, no dearer than the budget share. The rest is
/// <see cref="VenueScoring"/>. Candidates carry venue facts only: no manager, no contact data.
/// </summary>
public sealed class VenueCandidateService(
    EventFlowDbContext db, VenueAvailabilityService availability, VenueService venues, PlatformSettings platform,
    IOptions<AiServiceOptions> options)
{
    private const int MaxFeatureCodes = 10;
    private const int MaxBufferMinutes = 24 * 60;
    private const int ModelDescriptionLength = 400;

    public async Task<CandidateSearch> SearchAsync(Event ev, VenueShortlistFilters? filters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var f = Normalise(filters);
        if (ev.StartsAt is not { } start || ev.EndsAt is not { } end)
        {
            throw ProblemException.Conflict(ProblemTypes.InvalidState, "Set the event's start and end before looking for a venue.");
        }

        var from = start - TimeSpan.FromMinutes(f.SetupMinutes);
        var to = end + TimeSpan.FromMinutes(f.TeardownMinutes);
        if (VenueWindows.Validate(from, to, VenueWindows.MaxSearch) is { } windowError)
        {
            throw ProblemException.Validation("window", windowError);
        }

        var settings = options.Value;
        var attendees = f.Attendees ?? ev.ExpectedAttendance;
        var currency = await platform.DefaultCurrencyAsync(ct);
        var ceiling = await CeilingAsync(ev.Id, currency, f.BudgetSharePercent ?? settings.DefaultBudgetSharePercent, ct);

        var active = await db.Venues.CountAsync(v => v.IsActive && v.DeletedAt == null, ct);
        var free = await availability.FreeVenues(from, to).OrderBy(v => v.Id).Take(2000).ToListAsync(ct);
        var booked = Math.Max(0, active - free.Count);

        var otherCurrency = 0;
        var tooSmall = 0;
        var tooLarge = 0;
        var overBudget = 0;
        var passed = new List<(Venue Venue, decimal Price, PriceEstimate Estimate)>();
        var maxCapacity = Math.Max(attendees * settings.MaxCapacityFactor, attendees + 100m);
        foreach (var venue in free)
        {
            if (!string.Equals(venue.Currency, currency, StringComparison.Ordinal))
            {
                otherCurrency++;
                continue;
            }

            if (venue.Capacity < attendees)
            {
                tooSmall++;
                continue;
            }

            if (venue.Capacity > maxCapacity)
            {
                tooLarge++;
                continue;
            }

            var estimate = VenueAvailabilityService.Estimate(venue, from, to);
            _ = Money.TryParse(estimate.Amount, out var price);
            if (ceiling is { } limit && price > limit)
            {
                overBudget++;
                continue;
            }

            passed.Add((venue, price, estimate));
        }

        var codes = await venues.FeatureCodesAsync([.. passed.Select(p => p.Venue.Id)], ct);
        var (required, preferred) = await FeaturesAsync(ev.Id, f, ct);
        var inputs = passed.Select(p => new ScoringInput(p.Venue.Id, p.Venue.Name, p.Venue.Capacity, p.Price,
            codes.TryGetValue(p.Venue.Id, out var list) ? list.ToHashSet(StringComparer.Ordinal) : [])).ToList();
        var scored = VenueScoring.Score(inputs, new ScoringContext(attendees, ceiling, required, preferred))
            .Take(settings.MaxVenueCandidates).ToList();

        var byId = passed.ToDictionary(p => p.Venue.Id);
        var entries = new List<VenueShortlistEntry>(scored.Count);
        var forModel = new List<AiVenueCandidate>(scored.Count);
        foreach (var (s, index) in scored.Select((s, i) => (s, i)))
        {
            var (venue, _, estimate) = byId[s.Venue.VenueId];
            var features = codes.TryGetValue(venue.Id, out var list) ? list : [];
            entries.Add(new VenueShortlistEntry(venue.Id, index + 1, venue.Name, venue.City, venue.Capacity, features, estimate, s.Fit,
                s.Matched, s.Missing, VenueScoring.Final(s.Fit.Total, null), null, null, [], VenueAvailabilityStates.Available));
            forModel.Add(new AiVenueCandidate(venue.Id, venue.Name, venue.City, venue.Capacity, features,
                AiText.ForModel(venue.Description, ModelDescriptionLength), estimate.Amount, venue.Currency, s.Fit.Total, s.Missing));
        }

        return new CandidateSearch(ev.Id, from, to, attendees, currency, ceiling, entries, forModel,
            new VenueExclusions(active, booked, otherCurrency, tooSmall, tooLarge, overBudget), f);
    }

    /// <summary>Of these venues, the ones that are still free for the window (the same definition as the search).</summary>
    /// <summary>The current facts of the given venues and which of them are still free for the window (used at intake).</summary>
    public async Task<(IReadOnlyDictionary<Guid, LiveVenue> Live, IReadOnlySet<Guid> Free)> LiveAsync(
        IReadOnlyCollection<Guid> venueIds, DateTime from, DateTime to, CancellationToken ct)
    {
        var rows = await db.Venues.AsNoTracking().Where(v => venueIds.Contains(v.Id)).ToListAsync(ct);
        var codes = await venues.FeatureCodesAsync(venueIds, ct);
        var live = rows.ToDictionary(v => v.Id, v => new LiveVenue(v.Id, v.IsActive && v.DeletedAt == null, v.Name, v.City, v.Capacity,
            codes.TryGetValue(v.Id, out var list) ? list : [], VenueAvailabilityService.Estimate(v, from, to)));
        return (live, await StillFreeAsync(venueIds, from, to, ct));
    }

    public async Task<HashSet<Guid>> StillFreeAsync(IReadOnlyCollection<Guid> venueIds, DateTime from, DateTime to, CancellationToken ct) =>
        [.. await availability.FreeVenues(from, to).Where(v => venueIds.Contains(v.Id)).Select(v => v.Id).ToListAsync(ct)];

    private VenueShortlistFilters Normalise(VenueShortlistFilters? filters)
    {
        var f = filters ?? new VenueShortlistFilters();
        var required = (f.RequiredFeatures ?? []).Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var errors = new Dictionary<string, string[]>();
        if (f.Attendees is < 1 or > 1_000_000)
        {
            errors["attendees"] = ["Attendees must be between 1 and 1,000,000."];
        }

        if (f.BudgetSharePercent is < 1 or > 100)
        {
            errors["budgetSharePercent"] = ["The budget share is 1 to 100 percent."];
        }

        if (f.SetupMinutes is < 0 or > MaxBufferMinutes || f.TeardownMinutes is < 0 or > MaxBufferMinutes)
        {
            errors["setupMinutes"] = [$"Setup and teardown are 0 to {MaxBufferMinutes} minutes."];
        }

        if (required.Count > MaxFeatureCodes || required.Any(c => c.Length > 64))
        {
            errors["requiredFeatures"] = [$"At most {MaxFeatureCodes} feature codes."];
        }

        if (errors.Count > 0)
        {
            throw ProblemException.Validation(errors);
        }

        return f with { RequiredFeatures = required };
    }

    /// <summary>The most one venue may cost: the budget share of the event's budget (or of its planning request's limit).</summary>
    private async Task<decimal?> CeilingAsync(Guid eventId, string currency, int sharePercent, CancellationToken ct)
    {
        var budget = await db.EventBudgets.AsNoTracking().Where(b => b.EventId == eventId)
            .Select(b => new { b.TotalLimit, b.Currency }).FirstOrDefaultAsync(ct);
        decimal? limit = null;
        if (budget is not null && string.Equals(budget.Currency, currency, StringComparison.Ordinal))
        {
            limit = budget.TotalLimit;
        }
        else if (budget is null)
        {
            var request = await db.EventRequests.AsNoTracking().Where(r => r.EventId == eventId && r.BudgetLimit != null)
                .OrderByDescending(r => r.Version).Select(r => new { r.BudgetLimit, r.Currency }).FirstOrDefaultAsync(ct);
            if (request is { BudgetLimit: { } value } && (request.Currency is null || request.Currency == currency))
            {
                limit = value;
            }
        }

        return limit is { } l ? Math.Round(l * sharePercent / 100m, 2, MidpointRounding.AwayFromZero) : null;
    }

    /// <summary>
    /// Required features: the organizer's explicit codes plus those of the newest planning proposal that is still alive
    /// (Validated, or Approved = accepted). Preferred ones come from that proposal only. The proposal names features in
    /// free text, so each is matched to a venue feature by code or name; text that matches nothing is ignored.
    /// </summary>
    private async Task<(IReadOnlySet<string> Required, IReadOnlySet<string> Preferred)> FeaturesAsync(
        Guid eventId, VenueShortlistFilters f, CancellationToken ct)
    {
        var required = new HashSet<string>(f.RequiredFeatures ?? [], StringComparer.Ordinal);
        var preferred = new HashSet<string>(StringComparer.Ordinal);
        var alive = new[] { AiProposalStatus.Validated, AiProposalStatus.Approved };
        var rows = await db.AiProposals.AsNoTracking().Where(p => p.EventId == eventId && alive.Contains(p.Status))
            .OrderByDescending(p => p.Version).Take(5).Select(p => p.Payload).ToListAsync(ct);
        PlanVenueCriteria? criteria = null;
        foreach (var payload in rows)
        {
            if (JsonSerializer.Deserialize<StoredProposal>(payload, StoredProposal.Json)?.Plan?.VenueCriteria is { } found)
            {
                criteria = found;
                break;
            }
        }

        if (criteria is not null)
        {
            var catalogue = await db.VenueFeatures.AsNoTracking().Select(x => new { x.Code, x.Name }).ToListAsync(ct);
            string? Match(string text)
            {
                var key = Compact(text);
                return catalogue.FirstOrDefault(c => Compact(c.Code) == key || Compact(c.Name) == key)?.Code;
            }

            foreach (var code in criteria.RequiredFeatures.Select(Match).OfType<string>())
            {
                required.Add(code);
            }

            foreach (var code in criteria.PreferredFeatures.Select(Match).OfType<string>().Where(c => !required.Contains(c)))
            {
                preferred.Add(code);
            }
        }

        return (required, preferred);
    }

    private static string Compact(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
}

/// <summary>Venue-written text on its way to a model: scrubbed (no contact data, no links, no markup) and cut short.</summary>
internal static partial class AiText
{
    public static string? ForModel(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var clean = AiContextService.Redact(text) ?? "";
        clean = Markup().Replace(clean, " ");
        clean = Links().Replace(clean, "[link]");
        clean = Spaces().Replace(clean, " ").Trim();
        return clean.Length <= maxLength ? clean : clean[..maxLength].TrimEnd() + "…";
    }

    [System.Text.RegularExpressions.GeneratedRegex("[<>]", System.Text.RegularExpressions.RegexOptions.None, 100)]
    private static partial System.Text.RegularExpressions.Regex Markup();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)\b(?:https?://|www\.)\S+", System.Text.RegularExpressions.RegexOptions.None, 100)]
    private static partial System.Text.RegularExpressions.Regex Links();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+", System.Text.RegularExpressions.RegexOptions.None, 100)]
    private static partial System.Text.RegularExpressions.Regex Spaces();
}
