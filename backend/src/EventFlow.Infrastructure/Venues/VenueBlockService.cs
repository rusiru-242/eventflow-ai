using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Venues;

/// <summary>
/// Venue blocks (maintenance, private use): calendar entries that stop reservations. All operations are venue-scoped.
/// Overlap rules are enforced by the database: <c>ex_venue_blocks_no_overlap</c> (block vs block) and the
/// block/reservation trigger (EF002, block over an active reservation).
/// </summary>
public sealed class VenueBlockService(EventFlowDbContext db, VenueAccess access, AuditWriter audit, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<VenueBlockResponse>> ListAsync(Guid venueId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        await access.ForManageAsync(venueId, ct, track: false);
        var start = from ?? timeProvider.GetUtcNow().UtcDateTime;
        var end = to ?? start + VenueWindows.MaxAvailability;
        if (VenueWindows.Validate(start, end, VenueWindows.MaxBlock) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        return await RawSql.QueryAsync(db,
            """
            SELECT id, lower(during), upper(during), reason, created_at FROM venue_blocks
             WHERE venue_id = @p0 AND during && tstzrange(@p1, @p2, '[)')
             ORDER BY lower(during)
            """, [venueId, start, end],
            r => new VenueBlockResponse(r.GetGuid(0), venueId, VenueConflicts.Utc(r.GetDateTime(1)),
                VenueConflicts.Utc(r.GetDateTime(2)), r.GetString(3), VenueConflicts.Utc(r.GetDateTime(4))), ct);
    }

    public async Task<VenueBlockResponse> CreateAsync(Guid venueId, DateTime from, DateTime to, string reason, CancellationToken ct)
    {
        await access.ForManageAsync(venueId, ct, track: false);
        if (VenueWindows.Validate(from, to, VenueWindows.MaxBlock) is { } error)
        {
            throw ProblemException.Validation("to", error);
        }

        if (to <= timeProvider.GetUtcNow().UtcDateTime)
        {
            throw ProblemException.Validation("to", "A block must end in the future.");
        }

        var block = new VenueBlock { VenueId = venueId, During = new TimeWindow(from, to), Reason = reason.Trim() };
        db.VenueBlocks.Add(block);
        audit.Add(VenueAuditActions.BlockCreated, VenueAuditActions.BlockEntity, block.Id.ToString(), access.UserId,
            new { venueId, from, to });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Managers of this venue may see which event holds the slot; that is everyone who reached this point.
            var mayShowEvent = access.CanManage(await access.ForReadAsync(venueId, ct)) || access.Has(Permissions.Events.ReadAny);
            throw await VenueConflicts.TranslateAsync(db, ex, venueId, from, to, mayShowEvent, ct) ?? (Exception)ex;
        }

        return new VenueBlockResponse(block.Id, venueId, from, to, block.Reason, block.CreatedAt);
    }

    public async Task DeleteAsync(Guid venueId, Guid blockId, CancellationToken ct)
    {
        await access.ForManageAsync(venueId, ct, track: false);
        var block = await db.VenueBlocks.FirstOrDefaultAsync(b => b.Id == blockId && b.VenueId == venueId, ct)
                    ?? throw ProblemException.NotFound("The block does not exist.");
        db.VenueBlocks.Remove(block);
        audit.Add(VenueAuditActions.BlockDeleted, VenueAuditActions.BlockEntity, block.Id.ToString(), access.UserId,
            new { venueId, from = block.During.Start, to = block.During.End });
        await db.SaveChangesAsync(ct);
    }
}
