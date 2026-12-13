using System.Globalization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Venues;

/// <summary>Explicit audit actions for venues and reservations (in addition to the generic row-change trail).</summary>
public static class VenueAuditActions
{
    public const string ManagerAssigned = "venue.manager_assigned";
    public const string VenueDeleted = "venue.deleted";
    public const string BlockCreated = "venue.block_created";
    public const string BlockDeleted = "venue.block_deleted";
    public const string ReservationHeld = "reservation.held";
    public const string ReservationConfirmed = "reservation.confirmed";
    public const string ReservationReleased = "reservation.released";
    public const string ReservationExpired = "reservation.expired";
    public const string ReservationCancelled = "reservation.cancelled";
    public const string HoldExtended = "reservation.hold_extended";

    public const string VenueEntity = "Venue";
    public const string BlockEntity = "VenueBlock";
    public const string ReservationEntity = "VenueReservation";
}

/// <summary>Venues: list, read, create, edit (venue-scoped), manager assignment and soft delete.</summary>
public sealed class VenueService(
    EventFlowDbContext db, VenueAccess access, PlatformSettings settings, AuditWriter audit, TimeProvider timeProvider)
{
    public static readonly string[] SortFields = ["name", "city", "capacity", "createdAt"];

    private const int SlugAttempts = 20;

    public async Task<PagedResponse<VenueSummary>> ListAsync(VenueListQuery filter, PageRequest page, SortRequest sort, CancellationToken ct)
    {
        var query = db.Venues.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.City))
        {
            var city = EventService.EscapeLike(filter.City.Trim());
            query = query.Where(v => EF.Functions.ILike(v.City, city, "\\"));
        }

        if (filter.MinCapacity is { } min)
        {
            query = query.Where(v => v.Capacity >= min);
        }

        if (filter.Active is { } active)
        {
            query = query.Where(v => v.IsActive == active);
        }

        if (filter.ManagerId is { } managerId)
        {
            query = query.Where(v => v.ManagerId == managerId);
        }

        if (filter.Manageable)
        {
            var mine = access.Manageable().Select(v => v.Id);
            query = access.Has(EventFlow.Application.Authorization.Permissions.Venues.Manage) ? query.Where(v => mine.Contains(v.Id)) : query.Where(v => false);
        }

        query = await WithAllFeaturesAsync(query, filter.FeatureCodes, ct);
        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("city", false) => query.OrderBy(v => v.City).ThenBy(v => v.Name).ThenBy(v => v.Id),
            ("city", true) => query.OrderByDescending(v => v.City).ThenBy(v => v.Name).ThenBy(v => v.Id),
            ("capacity", false) => query.OrderBy(v => v.Capacity).ThenBy(v => v.Id),
            ("capacity", true) => query.OrderByDescending(v => v.Capacity).ThenBy(v => v.Id),
            ("createdat", false) => query.OrderBy(v => v.CreatedAt).ThenBy(v => v.Id),
            ("createdat", true) => query.OrderByDescending(v => v.CreatedAt).ThenBy(v => v.Id),
            (_, true) => query.OrderByDescending(v => v.Name).ThenBy(v => v.Id),
            _ => query.OrderBy(v => v.Name).ThenBy(v => v.Id),
        };

        var total = await query.CountAsync(ct);
        var venues = await query.Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var codes = await FeatureCodesAsync(venues.Select(v => v.Id).ToList(), ct);
        return PagedResponse<VenueSummary>.Create(venues.Select(v => ToSummary(v, codes)).ToList(), page, total);
    }

    public async Task<VenueResponse> GetAsync(Guid id, CancellationToken ct) => await ToResponseAsync(await access.ForReadAsync(id, ct), ct);

    public async Task<VenueResponse> CreateAsync(VenueCommand command, CancellationToken ct)
    {
        var currency = await CurrencyAsync(command.Currency, ct);
        await EnsureFeaturesExistAsync(command.Features, ct);
        var baseSlug = SlugGenerator.From(command.Name, "venue");

        for (var attempt = 0; ; attempt++)
        {
            var venue = new Venue
            {
                Name = command.Name.Trim(), Slug = await FreeSlugAsync(baseSlug, ct), AddressLine1 = command.AddressLine1.Trim(),
                City = command.City.Trim(), Country = command.Country.Trim().ToUpperInvariant(), Currency = currency,
                TimeZone = command.TimeZone.Trim(), ManagerId = access.ManagerForNewVenue,
            };
            Apply(venue, command, currency);
            db.Venues.Add(venue);
            foreach (var link in command.Features)
            {
                db.VenueFeatureLinks.Add(new VenueFeatureLink { VenueId = venue.Id, FeatureId = link.FeatureId, Notes = Normalize(link.Notes) });
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return await ToResponseAsync(venue, ct);
            }
            catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_venues_slug") && attempt < SlugAttempts)
            {
                db.ChangeTracker.Clear(); // another request took the slug: pick the next one
            }
        }
    }

    public async Task<VenueResponse> UpdateAsync(Guid id, VenueCommand command, uint version, CancellationToken ct)
    {
        var venue = await access.ForManageAsync(id, ct);
        if (venue.RowVersion != version)
        {
            throw EventService.PreconditionFailed();
        }

        var currency = await CurrencyAsync(command.Currency, ct);
        await EnsureFeaturesExistAsync(command.Features, ct);
        Apply(venue, command, currency);

        var links = await db.VenueFeatureLinks.Where(l => l.VenueId == id).ToListAsync(ct);
        var wanted = command.Features.ToDictionary(f => f.FeatureId);
        db.VenueFeatureLinks.RemoveRange(links.Where(l => !wanted.ContainsKey(l.FeatureId)));
        foreach (var link in links.Where(l => wanted.ContainsKey(l.FeatureId)))
        {
            link.Notes = Normalize(wanted[link.FeatureId].Notes);
        }

        foreach (var add in command.Features.Where(f => links.All(l => l.FeatureId != f.FeatureId)))
        {
            db.VenueFeatureLinks.Add(new VenueFeatureLink { VenueId = id, FeatureId = add.FeatureId, Notes = Normalize(add.Notes) });
        }

        // The venue row is always written (updated_at), so its xmin is checked even when only features changed.
        db.Entry(venue).Property(v => v.UpdatedAt).IsModified = true;
        db.Entry(venue).Property(v => v.RowVersion).OriginalValue = version;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }

        return await ToResponseAsync(venue, ct);
    }

    /// <summary>Assigns (or with null, removes) the venue's manager, who must hold the VenueManager role.</summary>
    public async Task<VenueResponse> AssignManagerAsync(Guid id, Guid? managerId, uint? version, CancellationToken ct)
    {
        var venue = await access.ForReadAsync(id, ct, track: true);
        if (version is { } v && venue.RowVersion != v)
        {
            throw EventService.PreconditionFailed();
        }

        if (managerId is { } candidate)
        {
            var isVenueManager = await db.UserRoles.AnyAsync(
                ur => ur.UserId == candidate && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == ReferenceData.Roles.VenueManager), ct);
            if (!isVenueManager)
            {
                throw ProblemException.Unprocessable(ProblemTypes.NotAVenueManager, "The user does not hold the VenueManager role.");
            }
        }

        var previous = venue.ManagerId;
        venue.ManagerId = managerId;
        audit.Add(VenueAuditActions.ManagerAssigned, VenueAuditActions.VenueEntity, venue.Id.ToString(), access.UserId,
            new { previousManagerId = previous, managerId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }

        return await ToResponseAsync(venue, ct);
    }

    /// <summary>
    /// Soft delete. Refused (409 venue-in-use) while a Confirmed reservation or an unexpired hold ends in the future.
    /// Runs under the venue's advisory lock, so no reservation can be inserted between the check and the delete.
    /// </summary>
    public async Task DeleteAsync(Guid id, uint? version, CancellationToken ct)
    {
        await db.InTransactionAsync(async c =>
        {
            await RawSql.LockVenueAsync(db, id, c);
            var venue = await access.ForManageAsync(id, c);
            if (version is { } v && venue.RowVersion != v)
            {
                throw EventService.PreconditionFailed();
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var active = await CountActiveReservationsAsync(id, now, c);
            if (active > 0)
            {
                throw ProblemException.Conflict(ProblemTypes.VenueInUse,
                    "The venue has active reservations that end in the future. Release or cancel them first.",
                    new Dictionary<string, object?> { ["activeReservations"] = active });
            }

            venue.DeletedAt = now;
            audit.Add(VenueAuditActions.VenueDeleted, VenueAuditActions.VenueEntity, venue.Id.ToString(), access.UserId);
            try
            {
                await db.SaveChangesAsync(c);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw EventService.PreconditionFailed();
            }

            return true;
        }, ct);
    }

    /// <summary>Confirmed reservations and unexpired holds of the venue that end after <paramref name="now"/>.</summary>
    private Task<long> CountActiveReservationsAsync(Guid venueId, DateTime now, CancellationToken ct) =>
        RawSql.ScalarAsync<long>(db,
            """
            SELECT count(*) FROM venue_reservations
             WHERE venue_id = @p0 AND upper(during) > @p1
               AND (status = 'Confirmed' OR (status = 'Held' AND hold_expires_at > @p1))
            """, [venueId, now], ct);

    internal async Task<IQueryable<Venue>> WithAllFeaturesAsync(IQueryable<Venue> query, IReadOnlyList<string> codes, CancellationToken ct)
    {
        if (codes.Count == 0)
        {
            return query;
        }

        var ids = await db.VenueFeatures.AsNoTracking().Where(f => codes.Contains(f.Code)).Select(f => f.Id).ToListAsync(ct);
        if (ids.Count != codes.Count)
        {
            return query.Where(v => false); // an unknown feature code: no venue has it
        }

        var count = ids.Count;
        return query.Where(v => db.VenueFeatureLinks.Count(l => l.VenueId == v.Id && ids.Contains(l.FeatureId)) == count);
    }

    internal async Task<Dictionary<Guid, List<string>>> FeatureCodesAsync(IReadOnlyCollection<Guid> venueIds, CancellationToken ct)
    {
        var rows = await (
                from l in db.VenueFeatureLinks.AsNoTracking()
                join f in db.VenueFeatures on l.FeatureId equals f.Id
                where venueIds.Contains(l.VenueId)
                orderby f.Code
                select new { l.VenueId, f.Code })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.VenueId).ToDictionary(g => g.Key, g => g.Select(r => r.Code).ToList());
    }

    internal static VenueSummary ToSummary(Venue v, IReadOnlyDictionary<Guid, List<string>> codes) => new(
        v.Id, v.Name, v.Slug, v.City, v.Country, v.Capacity, Money.Format(v.HourlyRate),
        v.DailyRate is { } d ? Money.Format(d) : null, v.Currency, v.TimeZone, v.IsActive, v.ManagerId,
        codes.TryGetValue(v.Id, out var list) ? list : []);

    private async Task<VenueResponse> ToResponseAsync(Venue v, CancellationToken ct)
    {
        var features = await (
                from l in db.VenueFeatureLinks.AsNoTracking()
                join f in db.VenueFeatures on l.FeatureId equals f.Id
                where l.VenueId == v.Id
                orderby f.Code
                select new VenueFeatureRef(f.Id, f.Code, f.Name, l.Notes))
            .ToListAsync(ct);
        return new VenueResponse(
            v.Id, v.Name, v.Slug, v.Description, v.AddressLine1, v.AddressLine2, v.City, v.Region, v.PostalCode, v.Country,
            v.Capacity, Money.Format(v.HourlyRate), v.DailyRate is { } d ? Money.Format(d) : null, v.Currency, v.TimeZone,
            v.IsActive, v.ManagerId, access.CanManage(v), features, v.CreatedAt, v.UpdatedAt,
            v.RowVersion.ToString(CultureInfo.InvariantCulture));
    }

    private static void Apply(Venue venue, VenueCommand c, string currency)
    {
        venue.Name = c.Name.Trim();
        venue.Description = Normalize(c.Description);
        venue.AddressLine1 = c.AddressLine1.Trim();
        venue.AddressLine2 = Normalize(c.AddressLine2);
        venue.City = c.City.Trim();
        venue.Region = Normalize(c.Region);
        venue.PostalCode = Normalize(c.PostalCode);
        venue.Country = c.Country.Trim().ToUpperInvariant();
        venue.Capacity = c.Capacity;
        venue.HourlyRate = c.HourlyRate;
        venue.DailyRate = c.DailyRate;
        venue.Currency = currency;
        venue.TimeZone = c.TimeZone.Trim();
        venue.IsActive = c.IsActive;
    }

    /// <summary>Venue rates use the platform currency (LKR) for now; anything else is 422 currency-not-allowed.</summary>
    private async Task<string> CurrencyAsync(string? requested, CancellationToken ct)
    {
        var platform = await settings.DefaultCurrencyAsync(ct);
        if (!string.IsNullOrWhiteSpace(requested) && !string.Equals(requested.Trim(), platform, StringComparison.OrdinalIgnoreCase))
        {
            throw ProblemException.Unprocessable(ProblemTypes.CurrencyNotAllowed, $"Venue rates must be in {platform}.");
        }

        return platform;
    }

    private async Task EnsureFeaturesExistAsync(IReadOnlyList<VenueFeatureLinkCommand> features, CancellationToken ct)
    {
        var ids = features.Select(f => f.FeatureId).Distinct().ToList();
        if (ids.Count != features.Count)
        {
            throw ProblemException.Validation("features", "Each feature may be listed once.");
        }

        var found = await db.VenueFeatures.CountAsync(f => ids.Contains(f.Id), ct);
        if (found != ids.Count)
        {
            throw ProblemException.Validation("features", "One or more features do not exist.");
        }
    }

    private async Task<string> FreeSlugAsync(string baseSlug, CancellationToken ct)
    {
        var prefix = EventService.EscapeLike(baseSlug);
        var taken = (await db.Venues.IgnoreQueryFilters()
                .Where(v => v.DeletedAt == null && (v.Slug == baseSlug || EF.Functions.Like(v.Slug, prefix + "-%", "\\")))
                .Select(v => v.Slug).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        for (var attempt = 1; ; attempt++)
        {
            var candidate = SlugGenerator.WithSuffix(baseSlug, attempt);
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    internal static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
