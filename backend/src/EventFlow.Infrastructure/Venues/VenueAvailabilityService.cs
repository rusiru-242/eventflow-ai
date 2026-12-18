using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Venues;

/// <summary>
/// Free-venue search with price estimates, and a venue's busy calendar. "Busy" means a block or an <b>active</b>
/// reservation: Confirmed, or Held with an unexpired hold (an expired hold is released before any new booking of the
/// venue, so it does not stop one). All windows are half-open <c>[from, to)</c>: back-to-back slots are free.
/// </summary>
public sealed class VenueAvailabilityService(EventFlowDbContext db, VenueAccess access, VenueService venues, TimeProvider timeProvider)
{
    public static readonly string[] SearchSortFields = ["capacity", "name", "hourlyRate"];

    public async Task<PagedResponse<VenueSearchResult>> SearchAsync(
        VenueSearchQuery filter, PageRequest page, SortRequest sort, CancellationToken ct)
    {
        if (VenueWindows.Validate(filter.From, filter.To, VenueWindows.MaxSearch) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        var query = FreeVenues(filter.From, filter.To);

        if (filter.MinCapacity is { } min)
        {
            query = query.Where(v => v.Capacity >= min);
        }

        if (!string.IsNullOrWhiteSpace(filter.City))
        {
            var city = EventService.EscapeLike(filter.City.Trim());
            query = query.Where(v => EF.Functions.ILike(v.City, city, "\\"));
        }

        query = await venues.WithAllFeaturesAsync(query, filter.FeatureCodes, ct);
        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("name", false) => query.OrderBy(v => v.Name).ThenBy(v => v.Id),
            ("name", true) => query.OrderByDescending(v => v.Name).ThenBy(v => v.Id),
            ("hourlyrate", false) => query.OrderBy(v => v.HourlyRate).ThenBy(v => v.Id),
            ("hourlyrate", true) => query.OrderByDescending(v => v.HourlyRate).ThenBy(v => v.Id),
            (_, true) => query.OrderByDescending(v => v.Capacity).ThenBy(v => v.Id),
            _ => query.OrderBy(v => v.Capacity).ThenBy(v => v.Id),
        };

        var total = await query.CountAsync(ct);
        var rows = await query.Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var codes = await venues.FeatureCodesAsync(rows.Select(v => v.Id).ToList(), ct);
        var items = rows.Select(v => new VenueSearchResult(VenueService.ToSummary(v, codes), Estimate(v, filter.From, filter.To))).ToList();
        return PagedResponse<VenueSearchResult>.Create(items, page, total);
    }

    /// <summary>
    /// Active venues with no block and no active reservation overlapping <c>[from, to)</c>. The one definition of "free":
    /// the venue search, the AI venue shortlist and its availability re-checks all use it.
    /// </summary>
    internal IQueryable<Venue> FreeVenues(DateTime from, DateTime to)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return db.Venues.FromSql(
                $"""
                 SELECT v.*, v.xmin FROM venues v
                  WHERE v.deleted_at IS NULL AND v.is_active
                    AND NOT EXISTS (
                        SELECT 1 FROM venue_reservations r
                         WHERE r.venue_id = v.id AND r.during && tstzrange({from}, {to}, '[)')
                           AND (r.status = 'Confirmed' OR (r.status = 'Held' AND r.hold_expires_at > {now})))
                    AND NOT EXISTS (
                        SELECT 1 FROM venue_blocks b
                         WHERE b.venue_id = v.id AND b.during && tstzrange({from}, {to}, '[)'))
                 """)
            .AsNoTracking();
    }

    /// <summary>
    /// The venue's busy intervals overlapping <c>[from, to)</c> (at most 92 days). Callers who can manage the venue also
    /// get block reasons and the reservation, event and organizer; everyone else gets only the kind and the times.
    /// </summary>
    public async Task<AvailabilityResponse> AvailabilityAsync(Guid venueId, DateTime from, DateTime to, CancellationToken ct)
    {
        if (VenueWindows.Validate(from, to, VenueWindows.MaxAvailability) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        var venue = await access.ForReadAsync(venueId, ct);
        var detailed = access.CanManage(venue);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var blocks = await RawSql.QueryAsync(db,
            """
            SELECT lower(during), upper(during), reason FROM venue_blocks
             WHERE venue_id = @p0 AND during && tstzrange(@p1, @p2, '[)')
            """, [venueId, from, to],
            r => new BusyInterval(BusyKind.Blocked, VenueConflicts.Utc(r.GetDateTime(0)), VenueConflicts.Utc(r.GetDateTime(1)),
                Reason: detailed ? r.GetString(2) : null), ct);

        var reservations = await RawSql.QueryAsync(db,
            """
            SELECT lower(r.during), upper(r.during), r.id, r.status, r.event_id, e.title, p.first_name || ' ' || p.last_name
              FROM venue_reservations r
              JOIN events e ON e.id = r.event_id
              LEFT JOIN user_profiles p ON p.user_id = e.organizer_id
             WHERE r.venue_id = @p0 AND r.during && tstzrange(@p1, @p2, '[)')
               AND (r.status = 'Confirmed' OR (r.status = 'Held' AND r.hold_expires_at > @p3))
            """, [venueId, from, to, now],
            r => detailed
                ? new BusyInterval(BusyKind.Reserved, VenueConflicts.Utc(r.GetDateTime(0)), VenueConflicts.Utc(r.GetDateTime(1)),
                    ReservationId: r.GetGuid(2), ReservationStatus: Enum.Parse<BookingStatus>(r.GetString(3)), EventId: r.GetGuid(4),
                    EventTitle: r.GetString(5), OrganizerName: r.IsDBNull(6) ? null : r.GetString(6))
                : new BusyInterval(BusyKind.Reserved, VenueConflicts.Utc(r.GetDateTime(0)), VenueConflicts.Utc(r.GetDateTime(1))), ct);

        var busy = blocks.Concat(reservations).OrderBy(b => b.From).ThenBy(b => b.To).ToList();
        return new AvailabilityResponse(venueId, from, to, detailed, busy);
    }

    internal static PriceEstimate Estimate(Venue venue, DateTime from, DateTime to)
    {
        var price = Price(venue, from, to);
        return new PriceEstimate(Money.Format(price.Amount), venue.Currency, price.Hours, price.Days, price.Basis);
    }

    internal static VenuePrice Price(Venue venue, DateTime from, DateTime to) =>
        VenuePricing.Estimate(venue.HourlyRate, venue.DailyRate, from, to, Zone(venue.TimeZone));

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
}
