using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Events;

/// <summary>Events: create, read, edit, soft delete, history, the exposed status transitions and the public listing.</summary>
public sealed class EventService(
    EventFlowDbContext db, EventAccess access, EventStatusChanger statusChanger, ReservationLedger reservations, AllocationLedger allocations,
    TimeProvider timeProvider)
{
    public static readonly string[] MineSortFields = ["updatedAt", "createdAt", "startsAt", "title"];
    public static readonly string[] PublicSortFields = ["startsAt"];

    /// <summary>The transitions the API exposes in this phase. The rest belong to the planning and approval phases.</summary>
    public static readonly IReadOnlySet<(EventStatus From, EventStatus To)> ExposedTransitions =
        new HashSet<(EventStatus, EventStatus)>
        {
            (EventStatus.Draft, EventStatus.Cancelled),
            (EventStatus.Scheduled, EventStatus.Published),
            (EventStatus.Scheduled, EventStatus.Cancelled),
            (EventStatus.Published, EventStatus.Cancelled),
            (EventStatus.Published, EventStatus.Completed),
        };

    private static readonly HashSet<EventStatus> ApprovalPathStarts = [EventStatus.Draft, EventStatus.ChangesRequested];

    private const int SlugAttempts = 20;

    public async Task<EventResponse> CreateAsync(CreateEventCommand command, CancellationToken ct)
    {
        var category = await ActiveCategoryAsync(command.CategoryId, ct);
        var baseSlug = SlugGenerator.From(command.Title);

        for (var attempt = 0; ; attempt++)
        {
            var slug = await FreeSlugAsync(baseSlug, ct);
            var ev = new Event
            {
                OrganizerId = access.UserId,
                CategoryId = category.Id,
                Title = command.Title.Trim(),
                Slug = slug,
                Description = Normalize(command.Description),
                TimeZone = command.TimeZone.Trim(),
                ExpectedAttendance = command.ExpectedAttendance,
                Visibility = command.Visibility,
                StartsAt = command.StartsAt,
                EndsAt = command.EndsAt,
            };
            db.Events.Add(ev);
            db.EventStatusHistory.Add(new EventStatusHistory
            {
                EventId = ev.Id, FromStatus = null, ToStatus = EventStatus.Draft, ChangedBy = access.UserId,
                ChangedAt = timeProvider.GetUtcNow().UtcDateTime,
            });

            try
            {
                await db.SaveChangesAsync(ct);
                return ToResponse(ev, category);
            }
            catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_events_slug") && attempt < SlugAttempts)
            {
                // Another request took the slug between the lookup and the insert: pick the next one.
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<PagedResponse<EventSummary>> ListMineAsync(
        PageRequest page, EventStatus? status, SortRequest sort, CancellationToken ct)
    {
        var userId = access.UserId;
        var query = db.Events.AsNoTracking().Where(e => e.OrganizerId == userId);
        if (status is { } s)
        {
            query = query.Where(e => e.Status == s);
        }

        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("createdat", false) => query.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id),
            ("createdat", true) => query.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id),
            ("startsat", false) => query.OrderBy(e => e.StartsAt).ThenBy(e => e.Id),
            ("startsat", true) => query.OrderByDescending(e => e.StartsAt).ThenBy(e => e.Id),
            ("title", false) => query.OrderBy(e => e.Title).ThenBy(e => e.Id),
            ("title", true) => query.OrderByDescending(e => e.Title).ThenBy(e => e.Id),
            (_, false) => query.OrderBy(e => e.UpdatedAt).ThenBy(e => e.Id),
            _ => query.OrderByDescending(e => e.UpdatedAt).ThenBy(e => e.Id),
        };

        var total = await query.CountAsync(ct);
        var rows = await query.Skip(page.Skip).Take(page.PageSize)
            .Join(db.EventCategories, e => e.CategoryId, c => c.Id, (e, c) => new { e, c })
            .ToListAsync(ct);
        var items = rows.Select(r => new EventSummary(
            r.e.Id, r.e.Title, r.e.Slug, r.e.Status, new CategoryRef(r.c.Id, r.c.Name, r.c.Slug), r.e.StartsAt, r.e.EndsAt,
            r.e.TimeZone, r.e.Visibility, r.e.UpdatedAt)).ToList();
        return PagedResponse<EventSummary>.Create(items, page, total);
    }

    /// <summary>Every event, for staff with events.read_any.</summary>
    public async Task<PagedResponse<EventAdminSummary>> ListAllAsync(
        EventListQuery filter, PageRequest page, SortRequest sort, CancellationToken ct)
    {
        var query = db.Events.AsNoTracking();
        if (filter.Status is { } status)
        {
            query = query.Where(e => e.Status == status);
        }

        if (filter.OrganizerId is { } organizer)
        {
            query = query.Where(e => e.OrganizerId == organizer);
        }

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            var categories = db.EventCategories.Where(c => c.Slug == filter.Category).Select(c => c.Id);
            query = query.Where(e => categories.Contains(e.CategoryId));
        }

        if (filter.From is { } from)
        {
            query = query.Where(e => e.StartsAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(e => e.StartsAt < to);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{EscapeLike(filter.Search.Trim())}%";
            query = query.Where(e => EF.Functions.ILike(e.Title, pattern, "\\"));
        }

        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("startsat", false) => query.OrderBy(e => e.StartsAt).ThenBy(e => e.Id),
            ("startsat", true) => query.OrderByDescending(e => e.StartsAt).ThenBy(e => e.Id),
            ("title", false) => query.OrderBy(e => e.Title).ThenBy(e => e.Id),
            ("title", true) => query.OrderByDescending(e => e.Title).ThenBy(e => e.Id),
            (_, false) => query.OrderBy(e => e.UpdatedAt).ThenBy(e => e.Id),
            _ => query.OrderByDescending(e => e.UpdatedAt).ThenBy(e => e.Id),
        };

        var total = await query.CountAsync(ct);
        var rows = await query.Skip(page.Skip).Take(page.PageSize)
            .Join(db.EventCategories, e => e.CategoryId, c => c.Id, (e, c) => new { e, c })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.e.OrganizerId).Distinct().ToList();
        var names = await db.UserProfiles.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => (p.FirstName + " " + p.LastName).Trim(), ct);
        var items = rows.Select(r => new EventAdminSummary(
            r.e.Id, r.e.Title, r.e.Slug, r.e.Status, new CategoryRef(r.c.Id, r.c.Name, r.c.Slug), r.e.OrganizerId,
            names.GetValueOrDefault(r.e.OrganizerId), r.e.StartsAt, r.e.EndsAt, r.e.TimeZone, r.e.Visibility, r.e.UpdatedAt)).ToList();
        return PagedResponse<EventAdminSummary>.Create(items, page, total);
    }

    public async Task<EventResponse> GetAsync(Guid id, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(id, ct);
        return ToResponse(ev, await CategoryAsync(ev.CategoryId, ct));
    }

    public async Task<EventResponse> UpdateAsync(Guid id, UpdateEventCommand command, uint version, CancellationToken ct)
    {
        var ev = await access.ForUpdateAsync(id, ct);
        if (ev.RowVersion != version)
        {
            throw PreconditionFailed();
        }

        var changed = ChangedFields(ev, command);
        var editable = EventEditRules.EditableFields(ev.Status);
        var forbidden = changed & ~editable;
        if (forbidden != EventField.None)
        {
            throw ProblemException.Conflict(ProblemTypes.NotEditable,
                $"These fields cannot be changed while the event is {ev.Status}.",
                new Dictionary<string, object?>
                {
                    ["eventStatus"] = ev.Status.ToString(),
                    ["fields"] = FieldNames(forbidden),
                    ["editable"] = FieldNames(editable),
                });
        }

        var category = changed.HasFlag(EventField.Category)
            ? await ActiveCategoryAsync(command.CategoryId, ct)
            : await CategoryAsync(ev.CategoryId, ct);

        ev.Title = command.Title.Trim();
        ev.Description = Normalize(command.Description);
        ev.CategoryId = category.Id;
        ev.TimeZone = command.TimeZone.Trim();
        ev.ExpectedAttendance = command.ExpectedAttendance;
        ev.Visibility = command.Visibility;
        ev.StartsAt = command.StartsAt;
        ev.EndsAt = command.EndsAt;

        // The xmin check also covers a change made between the read above and this save.
        db.Entry(ev).Property(e => e.RowVersion).OriginalValue = version;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw PreconditionFailed();
        }

        return ToResponse(ev, category);
    }

    /// <summary>
    /// Soft-deletes a Draft event and releases its venue reservation. Other events are cancelled instead, so their
    /// history stays visible.
    /// </summary>
    public async Task DeleteAsync(Guid id, uint? version, CancellationToken ct)
    {
        await access.ForUpdateAsync(id, ct);
        await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEventAsync(db, id, c);
            var ev = await access.ForUpdateAsync(id, c);
            if (version is { } v && ev.RowVersion != v)
            {
                throw PreconditionFailed();
            }

            if (ev.Status != EventStatus.Draft)
            {
                throw ProblemException.Conflict(ProblemTypes.NotEditable,
                    $"Only Draft events can be deleted; this event is {ev.Status}. Cancel it instead.");
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            ev.DeletedAt = now;
            await reservations.EndForEventAsync(id, Domain.Common.BookingStatus.Released, "event_deleted", now, access.UserId, c);
            await allocations.EndForEventAsync(id, "event_deleted", now, access.UserId, c);
            try
            {
                await db.SaveChangesAsync(c);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw PreconditionFailed();
            }

            return true;
        }, ct);
    }

    public async Task<IReadOnlyList<EventHistoryEntry>> HistoryAsync(Guid id, CancellationToken ct)
    {
        await access.ForReadAsync(id, ct);
        return await db.EventStatusHistory.AsNoTracking().Where(h => h.EventId == id)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new EventHistoryEntry(h.FromStatus, h.ToStatus, h.ChangedBy, h.Reason, h.ChangedAt))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Runs one of the <see cref="ExposedTransitions"/>. Callers who cannot see the event get 404; callers who can
    /// see it but lack the permission for this transition get 403; a legal transition reserved for a later phase is
    /// 409 <c>transition-not-available</c>; anything else is 409 <c>invalid-transition</c>.
    /// </summary>
    public async Task<EventResponse> TransitionAsync(Guid id, EventStatus to, string? reason, uint? version, CancellationToken ct)
    {
        var ev = await access.ForReadAsync(id, ct);
        if (!ExposedTransitions.Contains((ev.Status, to)) && EventStateMachine.CanTransition(ev.Status, to))
        {
            var route = to switch
            {
                EventStatus.UnderReview when ApprovalPathStarts.Contains(ev.Status) => "POST /api/v1/events/{id}/submit-for-approval",
                EventStatus.Scheduled when ev.Status == EventStatus.Approved => "POST /api/v1/events/{id}/schedule",
                EventStatus.Approved or EventStatus.Rejected or EventStatus.ChangesRequested when ev.Status == EventStatus.UnderReview
                    => "a decision on the approval request (POST /api/v1/approvals/{id}/decisions)",
                _ => null,
            };
            throw ProblemException.Conflict(ProblemTypes.TransitionNotAvailable,
                route is null
                    ? $"The transition from {ev.Status} to {to} is not available through the API yet."
                    : $"The transition from {ev.Status} to {to} goes through {route}.",
                new Dictionary<string, object?> { ["use"] = route });
        }

        if (EventStateMachine.CanTransition(ev.Status, to) && !MayRun(ev.OrganizerId, to))
        {
            throw ProblemException.Forbidden("You do not have permission to make this change.");
        }

        var actor = ev.OrganizerId == access.UserId ? TransitionActor.Organizer : TransitionActor.Admin;
        var changed = await statusChanger.ChangeAsync(id, to, actor, Normalize(reason), version, ct);
        return ToResponse(changed, await CategoryAsync(changed.CategoryId, ct));
    }

    public async Task<PagedResponse<PublicEventSummary>> ListPublicAsync(PublicEventQuery filter, PageRequest page, CancellationToken ct)
    {
        var query = db.Events.AsNoTracking()
            .Where(e => e.Status == EventStatus.Published && e.Visibility == EventVisibility.Public);

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var pattern = "%" + EscapeLike(filter.Q.Trim()) + "%";
            query = query.Where(e => EF.Functions.ILike(e.Title, pattern, "\\")
                                     || (e.Description != null && EF.Functions.ILike(e.Description, pattern, "\\")));
        }

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            var slug = filter.Category.Trim().ToLowerInvariant();
            query = query.Where(e => db.EventCategories.Any(c => c.Id == e.CategoryId && c.Slug == slug));
        }

        // Overlap with [from, to]: the event has not ended before `from` and starts no later than `to`.
        if (filter.From is { } from)
        {
            query = query.Where(e => e.EndsAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(e => e.StartsAt <= to);
        }

        query = filter.Descending
            ? query.OrderByDescending(e => e.StartsAt).ThenBy(e => e.Id)
            : query.OrderBy(e => e.StartsAt).ThenBy(e => e.Id);

        var total = await query.CountAsync(ct);
        var rows = await query.Skip(page.Skip).Take(page.PageSize)
            .Join(db.EventCategories, e => e.CategoryId, c => c.Id, (e, c) => new { e, c })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.e.Id).ToList();
        var cities = await VenueCitiesAsync(ids, ct);
        var tickets = (await db.TicketTypes.AsNoTracking().Where(t => ids.Contains(t.EventId))
                .Select(t => new { t.EventId, t.Capacity, t.Sold, t.Price, t.Currency }).ToListAsync(ct))
            .ToLookup(t => t.EventId);
        var items = rows.Select(r =>
        {
            var types = tickets[r.e.Id].ToList();
            var cheapest = types.OrderBy(t => t.Price).FirstOrDefault();
            return new PublicEventSummary(
                r.e.Id, r.e.Title, r.e.Slug, r.e.Description, new CategoryRef(r.c.Id, r.c.Name, r.c.Slug),
                r.e.StartsAt!.Value, r.e.EndsAt!.Value, r.e.TimeZone, cities.GetValueOrDefault(r.e.Id),
                types.Count == 0 ? null : types.Sum(t => Math.Max(0, t.Capacity - t.Sold)),
                cheapest is null ? null : Money.Format(cheapest.Price), cheapest?.Currency);
        }).ToList();
        return PagedResponse<PublicEventSummary>.Create(items, page, total);
    }

    /// <summary>A Published event by slug, Public or Private (a private event is reachable by its link only).</summary>
    public async Task<PublicEventResponse> GetPublicAsync(string slug, CancellationToken ct)
    {
        var normalized = slug.Trim().ToLowerInvariant();
        var ev = await db.Events.AsNoTracking()
                     .FirstOrDefaultAsync(e => e.Slug == normalized && e.Status == EventStatus.Published, ct)
                 ?? throw ProblemException.NotFound("The event does not exist.");
        var category = await CategoryAsync(ev.CategoryId, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var ticketTypes = await db.TicketTypes.AsNoTracking().Where(t => t.EventId == ev.Id)
            .OrderBy(t => t.Price).ThenBy(t => t.Name).ToListAsync(ct);

        return new PublicEventResponse(
            ev.Id, ev.Title, ev.Slug, ev.Description, new CategoryRef(category.Id, category.Name, category.Slug),
            ev.StartsAt!.Value, ev.EndsAt!.Value, ev.TimeZone, ev.Visibility,
            (await VenueCitiesAsync([ev.Id], ct)).GetValueOrDefault(ev.Id),
            ticketTypes.Select(t => new PublicTicketType(
                t.Id, t.Name, Money.Format(t.Price), t.Currency, t.Capacity - t.Sold, t.SalesStartsAt, t.SalesEndsAt,
                TicketTypeService.SalesOpen(t, now), t.Sold >= t.Capacity)).ToList());
    }

    /// <summary>The city of each event's Confirmed venue reservation (held venues are not public yet).</summary>
    private async Task<Dictionary<Guid, string>> VenueCitiesAsync(IReadOnlyList<Guid> eventIds, CancellationToken ct) =>
        (await (from r in db.VenueReservations.AsNoTracking()
                join v in db.Venues.IgnoreQueryFilters() on r.VenueId equals v.Id
                where eventIds.Contains(r.EventId) && r.Status == Domain.Common.BookingStatus.Confirmed
                select new { r.EventId, v.City }).ToListAsync(ct))
        .GroupBy(x => x.EventId).ToDictionary(g => g.Key, g => g.First().City);

    internal EventResponse ToResponse(Event ev, EventCategory category) => new(
        ev.Id, ev.Title, ev.Slug, ev.Description, ev.Status, new CategoryRef(category.Id, category.Name, category.Slug),
        ev.OrganizerId, ev.StartsAt, ev.EndsAt, ev.TimeZone, ev.ExpectedAttendance, ev.Visibility, ev.PublishedAt,
        ev.CancelledAt, ev.CancellationReason, ev.CreatedAt, ev.UpdatedAt,
        EventStateMachine.AllowedTargets(ev.Status)
            .Where(to => ExposedTransitions.Contains((ev.Status, to)) && MayRun(ev.OrganizerId, to)).ToList(),
        ev.RowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Publish and complete need <c>publish_own</c>, cancel needs <c>cancel_own</c>; <c>update_any</c> covers all.</summary>
    private bool MayRun(Guid organizerId, EventStatus to)
    {
        var own = to == EventStatus.Cancelled ? Permissions.Events.CancelOwn : Permissions.Events.PublishOwn;
        return (organizerId == access.UserId && access.Has(own)) || access.Has(Permissions.Events.UpdateAny);
    }

    private static EventField ChangedFields(Event ev, UpdateEventCommand c)
    {
        var changed = EventField.None;
        if (ev.Title != c.Title.Trim()) changed |= EventField.Title;
        if (ev.Description != Normalize(c.Description)) changed |= EventField.Description;
        if (ev.CategoryId != c.CategoryId) changed |= EventField.Category;
        if (ev.TimeZone != c.TimeZone.Trim()) changed |= EventField.TimeZone;
        if (ev.ExpectedAttendance != c.ExpectedAttendance) changed |= EventField.ExpectedAttendance;
        if (ev.Visibility != c.Visibility) changed |= EventField.Visibility;
        if (ev.StartsAt != c.StartsAt || ev.EndsAt != c.EndsAt) changed |= EventField.Schedule;
        return changed;
    }

    private static string[] FieldNames(EventField fields)
    {
        var names = new List<string>();
        if (fields.HasFlag(EventField.Title)) names.Add("title");
        if (fields.HasFlag(EventField.Description)) names.Add("description");
        if (fields.HasFlag(EventField.Category)) names.Add("categoryId");
        if (fields.HasFlag(EventField.TimeZone)) names.Add("timeZone");
        if (fields.HasFlag(EventField.ExpectedAttendance)) names.Add("expectedAttendance");
        if (fields.HasFlag(EventField.Visibility)) names.Add("visibility");
        if (fields.HasFlag(EventField.Schedule)) names.AddRange(["startsAt", "endsAt"]);
        return [.. names];
    }

    private async Task<string> FreeSlugAsync(string baseSlug, CancellationToken ct)
    {
        var prefix = EscapeLike(baseSlug);
        var taken = (await db.Events.IgnoreQueryFilters()
                .Where(e => e.DeletedAt == null && (e.Slug == baseSlug || EF.Functions.Like(e.Slug, prefix + "-%", "\\")))
                .Select(e => e.Slug).ToListAsync(ct))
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

    private async Task<EventCategory> ActiveCategoryAsync(Guid id, CancellationToken ct) =>
        await db.EventCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.IsActive, ct)
        ?? throw ProblemException.Validation("categoryId", "The category does not exist or is no longer active.");

    private async Task<EventCategory> CategoryAsync(Guid id, CancellationToken ct) =>
        await db.EventCategories.AsNoTracking().FirstAsync(c => c.Id == id, ct);

    internal static ProblemException PreconditionFailed() => new(412, ProblemTypes.PreconditionFailed,
        "The record was changed by someone else. Reload it and try again.");

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
