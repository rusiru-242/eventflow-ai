using System.Text.Json;
using System.Text.RegularExpressions;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// The only data the AI service can read. Event context is available while the event has an active run, and nothing here
/// names a person: no organizer, no attendees; e-mail addresses and phone numbers in free text are removed.
/// </summary>
public sealed partial class AiContextService(
    EventFlowDbContext db, VenueAvailabilityService venues, EquipmentStock stock, PlanningRequestService requests,
    PlatformSettings platform, TimeProvider timeProvider)
{
    private const int MaxCatalogueItems = 100;

    public async Task<AiEventContext> EventAsync(Guid eventId, CancellationToken ct)
    {
        var run = await db.AiWorkflows.AsNoTracking()
                      .Where(w => w.EventId == eventId &&
                                  (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running))
                      .Select(w => new { w.EventRequestId }).FirstOrDefaultAsync(ct)
                  ?? throw ProblemException.NotFound("There is no active run for this event.");
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct)
                 ?? throw ProblemException.NotFound("The event does not exist.");
        var category = await db.EventCategories.AsNoTracking().Where(c => c.Id == ev.CategoryId).Select(c => c.Name)
            .FirstOrDefaultAsync(ct);
        var request = requests.ToContext(await db.EventRequests.AsNoTracking().FirstAsync(r => r.Id == run.EventRequestId, ct));
        var requirements = request.Requirements with
        {
            Notes = Redact(request.Requirements.Notes),
            EquipmentWishes = [.. request.Requirements.EquipmentWishes.Select(w => w with { CategoryOrItem = Redact(w.CategoryOrItem)! })],
        };
        return new AiEventContext(ev.Id, Redact(ev.Title)!, Redact(ev.Description), category, ev.TimeZone, ev.StartsAt, ev.EndsAt,
            Redact(request.Objectives)!, requirements, await platform.DefaultCurrencyAsync(ct));
    }

    public async Task<IReadOnlyList<AiVenueContext>> VenuesAsync(
        DateTime from, DateTime to, int? minCapacity, IReadOnlyList<string> features, CancellationToken ct)
    {
        var page = await venues.SearchAsync(new VenueSearchQuery(from, to, minCapacity, features, null),
            new PageRequest(1, MaxCatalogueItems), new SortRequest("capacity", false), ct);
        return
        [
            .. page.Items.Select(i => new AiVenueContext(i.Venue.Id, i.Venue.Name, i.Venue.City, i.Venue.Capacity,
                i.Venue.FeatureCodes, i.Price.Amount, i.Price.Currency)),
        ];
    }

    public async Task<IReadOnlyList<AiEquipmentContext>> EquipmentAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        var items = await (from e in db.Equipment.AsNoTracking()
                           join c in db.EquipmentCategories.AsNoTracking() on e.CategoryId equals c.Id
                           where e.IsActive
                           orderby c.Name, e.Name
                           select new { e.Id, Category = c.Name }).Take(MaxCatalogueItems).ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        var rows = await stock.ReadAsync(ids, ct);
        var peaks = await stock.PeakAsync(ids, from, to, timeProvider.GetUtcNow().UtcDateTime, ct);
        return
        [
            .. items.Where(i => rows.ContainsKey(i.Id)).Select(i =>
            {
                var row = rows[i.Id];
                return new AiEquipmentContext(row.Id, row.Name, i.Category, row.Capacity,
                    Math.Max(0, row.Capacity - peaks.GetValueOrDefault(i.Id)), Money.Format(row.DailyRate), row.Currency);
            }),
        ];
    }

    public async Task<IReadOnlyList<AiBudgetRuleContext>> BudgetRulesAsync(CancellationToken ct)
    {
        var rules = await db.BudgetRules.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Code).ToListAsync(ct);
        return
        [
            .. rules.Select(r => new AiBudgetRuleContext(r.Code, r.Name, r.RuleType.ToString(), r.Severity.ToString(),
                JsonSerializer.Deserialize<JsonElement>(r.Parameters))),
        ];
    }

    internal static string? Redact(string? text) =>
        text is null ? null : PhoneNumber().Replace(EmailAddress().Replace(text, "[email]"), "[phone]");

    [GeneratedRegex(@"[^\s@<>()]+@[^\s@<>()]+\.[^\s@<>().,]+", RegexOptions.None, 100)]
    private static partial Regex EmailAddress();

    // Nine or more digits, optionally grouped: long enough that dates, times and headcounts are left alone.
    [GeneratedRegex(@"\+?\(?\d(?:[ ()]?\d){8,14}", RegexOptions.None, 100)]
    private static partial Regex PhoneNumber();
}
