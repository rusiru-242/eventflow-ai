using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace EventFlow.Infrastructure.Ai;

/// <summary>The outcome of the deterministic equipment search: the needs, the lines, and what the model gets to see.</summary>
public sealed record ResourceSearch(
    Guid EventId, DateTime From, DateTime To, int Attendees, string Currency, IReadOnlyList<ResourceNeed> Needs,
    IReadOnlyList<ResourceLine> Lines, IReadOnlyList<AiResourceNeed> ForModel, ResourceExclusions Exclusions, ResourceFilters Filters,
    string Title, string? Description, string TimeZone)
{
    public int CandidateCount => ForModel.Sum(n => n.Candidates.Count);
}

/// <summary>
/// The rule-based equipment search (no AI). Needs come from the organizer, the newest planning proposal that is still alive
/// and the planning request; each is matched against the closed catalog of active equipment in the platform currency. Stock
/// is read by the Phase 07 reads (<see cref="EquipmentStock"/>: capacity, and the exact peak of Confirmed and unexpired Held
/// allocations over the window), never re-implemented. Candidates carry catalog facts only: no staff, no contact data.
/// </summary>
public sealed class ResourceCandidateService(
    EventFlowDbContext db, EquipmentStock stock, PlanningRequestService requests, PlatformSettings platform,
    IOptions<AiServiceOptions> options, TimeProvider timeProvider)
{
    private const int MaxBufferMinutes = 24 * 60;
    private const int MaxOrganizerNeeds = 20;
    private const int ModelDescriptionLength = 300;
    private const int ModelNotesLength = 200;

    public async Task<ResourceSearch> SearchAsync(Event ev, ResourceFilters? filters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var f = Normalise(filters);
        if (ev.StartsAt is not { } start || ev.EndsAt is not { } end)
        {
            throw ProblemException.Conflict(ProblemTypes.InvalidState, "Set the event's start and end before building an equipment list.");
        }

        var from = start - TimeSpan.FromMinutes(f.SetupMinutes);
        var to = end + TimeSpan.FromMinutes(f.TeardownMinutes);
        if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } windowError)
        {
            throw ProblemException.Validation("window", windowError);
        }

        var settings = options.Value;
        var attendees = f.Attendees ?? ev.ExpectedAttendance;
        var currency = await platform.DefaultCurrencyAsync(ct);
        var needs = await NeedsAsync(ev.Id, f, ct);
        var catalog = await CatalogAsync(ev.Id, from, to, currency, ct);
        var price = Pricing(ev.TimeZone, from, to);

        var lines = new List<ResourceLine>(needs.Count);
        var forModel = new List<AiResourceNeed>(needs.Count);
        var used = 0;
        var matched = new HashSet<Guid>();
        foreach (var need in needs)
        {
            var take = Math.Min(settings.MaxResourceCandidatesPerNeed, Math.Max(0, settings.MaxResourceCandidates - used));
            var candidates = ResourceRules.Candidates(need, catalog.Items, take);
            var offered = ResourceRules.TopTier(need, candidates);
            used += candidates.Count;
            foreach (var c in candidates)
            {
                matched.Add(c.Id);
            }

            var baseline = ResourceRules.Baseline(need, attendees, settings.ResourceRatios, settings.MaxResourceQuantity);
            var band = ResourceRules.Band(baseline, settings.ResourceBandPercent, settings.MaxResourceQuantity);
            lines.Add(ResourceRules.BuildLine(need, candidates, baseline, band, settings.MaxResourceItemsPerLine, price, currency));
            forModel.Add(new AiResourceNeed(need.Key, need.Label, need.Notes, baseline, band,
                [.. offered.Select(c => new AiResourceCandidate(c.Id, c.Name, c.Category, AiText.ForModel(c.Description, ModelDescriptionLength),
                    c.IsSerialized, c.Capacity, c.Available, Money.Format(c.DailyRate), c.Currency))]));
        }

        return new ResourceSearch(ev.Id, from, to, attendees, currency, needs, lines, forModel,
            new ResourceExclusions(catalog.Considered, catalog.Inactive, catalog.OtherCurrency, Math.Max(0, catalog.Items.Count - matched.Count)),
            f, AiText.ForModel(ev.Title, 200) ?? "Event", AiText.ForModel(ev.Description, 600), ev.TimeZone);
    }

    /// <summary>Prices a quantity for the window the way an allocation does (calendar days in the event's time zone).</summary>
    public static ResourcePricing Pricing(string timeZone, DateTime from, DateTime to)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found) ? found : TimeZoneInfo.Utc;
        return (rate, quantity) =>
        {
            var cost = EquipmentCost.Estimate(rate, Math.Max(1, quantity), from, to, zone);
            return (cost.Amount, cost.Days);
        };
    }

    /// <summary>The current facts of the given items for the window (used at intake and to refresh a stored list).</summary>
    public async Task<IReadOnlyDictionary<Guid, CatalogItem>> LiveAsync(
        Guid eventId, IReadOnlyCollection<Guid> ids, DateTime from, DateTime to, CancellationToken ct)
    {
        var rows = await db.Equipment.AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new
        {
            e.Id, e.Name, e.Sku, e.Description, e.IsSerialized, e.IsActive, e.DailyRate, e.Currency,
            Category = db.EquipmentCategories.Where(c => c.Id == e.CategoryId).Select(c => c.Name).FirstOrDefault(),
        }).ToListAsync(ct);
        var read = await stock.ReadAsync(ids, ct);
        var peaks = await stock.PeakAsync(ids, from, to, timeProvider.GetUtcNow().UtcDateTime, ct);
        var held = await HeldByEventAsync(eventId, ids, from, to, ct);
        return rows.Where(r => read.ContainsKey(r.Id)).ToDictionary(r => r.Id, r => new CatalogItem(r.Id, r.Name, r.Sku, r.Category ?? "Other",
            r.Description, r.IsSerialized, r.IsActive && read[r.Id].IsActive, r.Currency, r.DailyRate, read[r.Id].Capacity,
            peaks.GetValueOrDefault(r.Id), held.GetValueOrDefault(r.Id)));
    }

    private sealed record Catalog(IReadOnlyList<CatalogItem> Items, int Considered, int Inactive, int OtherCurrency);

    private async Task<Catalog> CatalogAsync(Guid eventId, DateTime from, DateTime to, string currency, CancellationToken ct)
    {
        var all = await db.Equipment.AsNoTracking().OrderBy(e => e.Id).Take(2000).Select(e => new
        {
            e.Id, e.IsActive, e.Currency,
        }).ToListAsync(ct);
        var inactive = all.Count(e => !e.IsActive);
        var other = all.Count(e => e.IsActive && !string.Equals(e.Currency, currency, StringComparison.Ordinal));
        var ids = all.Where(e => e.IsActive && string.Equals(e.Currency, currency, StringComparison.Ordinal)).Select(e => e.Id).ToList();
        var live = await LiveAsync(eventId, ids, from, to, ct);
        return new Catalog([.. live.Values.Where(i => i.IsActive).OrderBy(i => i.Id)], all.Count, inactive, other);
    }

    private async Task<Dictionary<Guid, int>> HeldByEventAsync(Guid eventId, IReadOnlyCollection<Guid> ids, DateTime from, DateTime to, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // The range column cannot be compared inside the query; one event holds few allocations, so overlap is checked here.
        var mine = await db.ResourceAllocations.AsNoTracking()
            .Where(a => a.EventId == eventId && ids.Contains(a.EquipmentId) &&
                        (a.Status == BookingStatus.Confirmed || (a.Status == BookingStatus.Held && a.HoldExpiresAt > now)))
            .Select(a => new { a.EquipmentId, a.Quantity, a.During }).ToListAsync(ct);
        var rows = mine.Where(a => a.During.Start < to && a.During.End > from)
            .GroupBy(a => a.EquipmentId).Select(g => new { Id = g.Key, Quantity = g.Sum(a => a.Quantity) }).ToList();
        return rows.ToDictionary(r => r.Id, r => r.Quantity);
    }

    /// <summary>
    /// The needs of an event: those the organizer typed, then the equipment needs of the newest planning proposal that is still
    /// alive (Validated, or Approved = accepted), then the equipment wishes of the newest planning request. Text is scrubbed.
    /// </summary>
    private async Task<IReadOnlyList<ResourceNeed>> NeedsAsync(Guid eventId, ResourceFilters f, CancellationToken ct)
    {
        var raw = new List<ResourceRules.RawNeed>();
        raw.AddRange((f.Needs ?? []).Select(n => new ResourceRules.RawNeed(
            AiText.ForModel(n.Category, ResourceRules.MaxLabel) ?? "", n.Quantity, ResourceSources.Organizer, AiText.ForModel(n.Notes, ModelNotesLength))));

        var alive = new[] { AiProposalStatus.Validated, AiProposalStatus.Approved };
        var payloads = await db.AiProposals.AsNoTracking().Where(p => p.EventId == eventId && alive.Contains(p.Status))
            .OrderByDescending(p => p.Version).Take(8).Select(p => p.Payload).ToListAsync(ct);
        foreach (var payload in payloads)
        {
            if (JsonSerializer.Deserialize<StoredProposal>(payload, StoredProposal.Json)?.Plan is { } plan)
            {
                raw.AddRange(plan.EquipmentNeeds.Select(n => new ResourceRules.RawNeed(
                    AiText.ForModel(n.Category, ResourceRules.MaxLabel) ?? "", n.Quantity, ResourceSources.Plan,
                    AiText.ForModel(n.Notes, ModelNotesLength))));
                break;
            }
        }

        var request = await db.EventRequests.AsNoTracking().Where(r => r.EventId == eventId).OrderByDescending(r => r.Version)
            .FirstOrDefaultAsync(ct);
        if (request is not null)
        {
            raw.AddRange(requests.ToContext(request).Requirements.EquipmentWishes.Select(w => new ResourceRules.RawNeed(
                AiText.ForModel(w.CategoryOrItem, ResourceRules.MaxLabel) ?? "", w.Quantity, ResourceSources.Request, null)));
        }

        return ResourceRules.Normalise(raw, options.Value.MaxResourceNeeds, options.Value.MaxResourceQuantity);
    }

    private ResourceFilters Normalise(ResourceFilters? filters)
    {
        var f = filters ?? new ResourceFilters();
        var errors = new Dictionary<string, string[]>();
        if (f.Attendees is < 1 or > 1_000_000)
        {
            errors["attendees"] = ["Attendees must be between 1 and 1,000,000."];
        }

        if (f.SetupMinutes is < 0 or > MaxBufferMinutes || f.TeardownMinutes is < 0 or > MaxBufferMinutes)
        {
            errors["setupMinutes"] = [$"Setup and teardown are 0 to {MaxBufferMinutes} minutes."];
        }

        var needs = f.Needs ?? [];
        if (needs.Count > MaxOrganizerNeeds || needs.Any(n => n is null || string.IsNullOrWhiteSpace(n.Category) || n.Category.Length > 200 ||
                                                              n.Quantity is < 1 || n.Quantity > options.Value.MaxResourceQuantity))
        {
            errors["needs"] = [$"At most {MaxOrganizerNeeds} needs, each with a name and a quantity from 1 to {options.Value.MaxResourceQuantity}."];
        }

        if (errors.Count > 0)
        {
            throw ProblemException.Validation(errors);
        }

        return f with { Needs = [.. needs.Select(n => n with { Category = n.Category.Trim() })] };
    }
}
