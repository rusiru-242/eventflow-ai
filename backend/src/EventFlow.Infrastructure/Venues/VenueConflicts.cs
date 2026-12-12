using EventFlow.Application.Common;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.Infrastructure.Venues;

/// <summary>
/// Turns the database's overlap errors into ProblemDetails that name the conflicting window
/// (DATABASE_DESIGN.md §4.5): 23P01 on reservations → venue-conflict, on blocks → block-overlap;
/// EF001 → venue-blocked; EF002 → venue-block-conflict. The window is looked up after the failed transaction
/// rolled back, so it is the best current answer, not a lock-protected one.
/// </summary>
internal static class VenueConflicts
{
    public const string ReservationExclusion = "ex_venue_reservations_no_overlap";
    public const string BlockExclusion = "ex_venue_blocks_no_overlap";

    public static string? SqlState(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pg)
            {
                return pg.SqlState;
            }
        }

        return null;
    }

    public static string? Constraint(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pg)
            {
                return pg.ConstraintName;
            }
        }

        return null;
    }

    /// <summary>The ProblemException for <paramref name="exception"/>, or null when it is not an overlap error.</summary>
    public static async Task<ProblemException?> TranslateAsync(
        EventFlowDbContext db, Exception exception, Guid venueId, DateTime from, DateTime to, bool includeEventTitle, CancellationToken ct)
    {
        switch (SqlState(exception))
        {
            case PostgresErrorCodes.ExclusionViolation when Constraint(exception) == BlockExclusion:
            {
                var block = await OverlappingBlockAsync(db, venueId, from, to, ct);
                return ProblemException.Conflict(ProblemTypes.BlockOverlap, "The block overlaps another block of this venue.",
                    Window(block?.From, block?.To, null));
            }

            case PostgresErrorCodes.ExclusionViolation:
            {
                var reservation = await OverlappingReservationAsync(db, venueId, from, to, ct);
                return ProblemException.Conflict(ProblemTypes.VenueConflict, "The venue is already reserved for an overlapping period.",
                    Window(reservation?.From, reservation?.To, null));
            }

            case "EF001":
            {
                var block = await OverlappingBlockAsync(db, venueId, from, to, ct);
                return ProblemException.Conflict(ProblemTypes.VenueBlocked, "The venue is blocked during the requested period.",
                    Window(block?.From, block?.To, null));
            }

            case "EF002":
            {
                var reservation = await OverlappingReservationAsync(db, venueId, from, to, ct);
                return ProblemException.Conflict(ProblemTypes.VenueBlockConflict, "The block overlaps an active reservation.",
                    Window(reservation?.From, reservation?.To, includeEventTitle ? reservation?.EventTitle : null));
            }

            default:
                return null;
        }
    }

    private static Dictionary<string, object?> Window(DateTime? from, DateTime? to, string? eventTitle)
    {
        var conflict = new Dictionary<string, object?>();
        if (from is { } f && to is { } t)
        {
            conflict["from"] = f;
            conflict["to"] = t;
        }

        if (eventTitle is not null)
        {
            conflict["eventTitle"] = eventTitle;
        }

        return new Dictionary<string, object?> { ["conflict"] = conflict };
    }

    private sealed record Interval(DateTime From, DateTime To, string? EventTitle);

    private static async Task<Interval?> OverlappingBlockAsync(EventFlowDbContext db, Guid venueId, DateTime from, DateTime to, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var rows = await RawSql.QueryAsync(db,
            """
            SELECT lower(during), upper(during) FROM venue_blocks
             WHERE venue_id = @p0 AND during && tstzrange(@p1, @p2, '[)')
             ORDER BY lower(during) LIMIT 1
            """, [venueId, from, to], r => new Interval(Utc(r.GetDateTime(0)), Utc(r.GetDateTime(1)), null), ct);
        return rows.FirstOrDefault();
    }

    private static async Task<Interval?> OverlappingReservationAsync(
        EventFlowDbContext db, Guid venueId, DateTime from, DateTime to, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var rows = await RawSql.QueryAsync(db,
            """
            SELECT lower(r.during), upper(r.during), e.title FROM venue_reservations r
              JOIN events e ON e.id = r.event_id
             WHERE r.venue_id = @p0 AND r.status IN ('Held', 'Confirmed') AND r.during && tstzrange(@p1, @p2, '[)')
             ORDER BY lower(r.during) LIMIT 1
            """, [venueId, from, to], r => new Interval(Utc(r.GetDateTime(0)), Utc(r.GetDateTime(1)), r.GetString(2)), ct);
        return rows.FirstOrDefault();
    }

    internal static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
