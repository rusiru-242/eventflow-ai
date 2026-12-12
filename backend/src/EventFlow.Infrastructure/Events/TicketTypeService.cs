using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Events;

/// <summary>
/// Ticket types of an event. Freely editable in Draft, ChangesRequested, Approved and Scheduled. Once Published,
/// only capacity increases and sales-window extensions are allowed. Capacity never drops below the seats sold, and
/// a ticket type can only be deleted before anything was sold or queued for it. The currency is the platform default.
/// </summary>
public sealed class TicketTypeService(
    EventFlowDbContext db, EventAccess access, PlatformSettings settings)
{
    public async Task<IReadOnlyList<TicketTypeResponse>> ListAsync(Guid eventId, CancellationToken ct)
    {
        await access.ForReadAsync(eventId, ct);
        var rows = await db.TicketTypes.AsNoTracking().Where(t => t.EventId == eventId)
            .OrderBy(t => t.Price).ThenBy(t => t.Name).ToListAsync(ct);
        return rows.Select(ToResponse).ToList();
    }

    public async Task<TicketTypeResponse> GetAsync(Guid eventId, Guid id, CancellationToken ct)
    {
        await access.ForReadAsync(eventId, ct);
        return ToResponse(await FindAsync(eventId, id, track: false, ct));
    }

    public async Task<TicketTypeResponse> CreateAsync(Guid eventId, TicketTypeCommand command, CancellationToken ct)
    {
        var ev = await access.ForUpdateAsync(eventId, ct);
        if (!EventEditRules.TicketTypesEditable(ev.Status))
        {
            throw NotEditable(ev.Status);
        }

        var currency = await CheckCurrencyAsync(command.Currency, ct);
        CheckSalesWindow(ev, command);
        var ticketType = new TicketType
        {
            EventId = eventId,
            Name = command.Name.Trim(),
            Price = command.Price,
            Currency = currency,
            Capacity = command.Capacity,
            SalesStartsAt = command.SalesStartsAt,
            SalesEndsAt = command.SalesEndsAt,
        };
        db.TicketTypes.Add(ticketType);
        await SaveAsync(ct);
        return ToResponse(ticketType);
    }

    public async Task<TicketTypeResponse> UpdateAsync(Guid eventId, Guid id, TicketTypeCommand command, uint version, CancellationToken ct)
    {
        var ev = await access.ForUpdateAsync(eventId, ct);
        var ticketType = await FindAsync(eventId, id, track: true, ct);
        if (ticketType.RowVersion != version)
        {
            throw EventService.PreconditionFailed();
        }

        var currency = await CheckCurrencyAsync(command.Currency, ct);
        if (EventEditRules.TicketTypesExtendable(ev.Status))
        {
            CheckExtensionOnly(ticketType, command);
        }
        else if (!EventEditRules.TicketTypesEditable(ev.Status))
        {
            throw NotEditable(ev.Status);
        }

        if (command.Capacity < ticketType.Sold)
        {
            throw ProblemException.Conflict(ProblemTypes.CapacityBelowSold,
                $"Capacity cannot be lower than the {ticketType.Sold} seats already sold.",
                new Dictionary<string, object?> { ["sold"] = ticketType.Sold });
        }

        CheckSalesWindow(ev, command);
        ticketType.Name = command.Name.Trim();
        ticketType.Price = command.Price;
        ticketType.Currency = currency;
        ticketType.Capacity = command.Capacity;
        ticketType.SalesStartsAt = command.SalesStartsAt;
        ticketType.SalesEndsAt = command.SalesEndsAt;

        // xmin also changes when a seat is sold, so a sale between the read and the save is a 412, never a lost update.
        db.Entry(ticketType).Property(t => t.RowVersion).OriginalValue = version;
        await SaveAsync(ct);
        return ToResponse(ticketType);
    }

    public async Task DeleteAsync(Guid eventId, Guid id, CancellationToken ct)
    {
        var ev = await access.ForUpdateAsync(eventId, ct);
        if (!EventEditRules.TicketTypesEditable(ev.Status))
        {
            throw NotEditable(ev.Status);
        }

        var ticketType = await FindAsync(eventId, id, track: true, ct);
        var referenced = ticketType.Sold > 0
                         || await db.EventRegistrations.AnyAsync(r => r.TicketTypeId == id, ct)
                         || await db.Waitlist.AnyAsync(w => w.TicketTypeId == id, ct);
        if (referenced)
        {
            throw ProblemException.Conflict(ProblemTypes.TicketTypeInUse,
                "This ticket type has registrations or waitlist entries and cannot be deleted. Lower its capacity instead.");
        }

        db.TicketTypes.Remove(ticketType);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }
    }

    /// <summary>True while the sales window is open (an open-ended bound counts as open).</summary>
    public static bool SalesOpen(TicketType t, DateTime utcNow) =>
        (t.SalesStartsAt is null || t.SalesStartsAt <= utcNow) && (t.SalesEndsAt is null || t.SalesEndsAt > utcNow);

    internal static TicketTypeResponse ToResponse(TicketType t) => new(
        t.Id, t.EventId, t.Name, Money.Format(t.Price), t.Currency, t.Capacity, t.Sold, t.Capacity - t.Sold,
        t.SalesStartsAt, t.SalesEndsAt, t.RowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static void CheckExtensionOnly(TicketType current, TicketTypeCommand command)
    {
        var problems = new List<string>();
        if (command.Name.Trim() != current.Name) problems.Add("name");
        if (command.Price != current.Price) problems.Add("price");
        if (command.Capacity < current.Capacity) problems.Add("capacity");
        if (command.SalesStartsAt != current.SalesStartsAt) problems.Add("salesStartsAt");
        var shortened = current.SalesEndsAt switch
        {
            null => command.SalesEndsAt is not null,
            { } end => command.SalesEndsAt is { } next && next < end,
        };
        if (shortened) problems.Add("salesEndsAt");

        if (problems.Count > 0)
        {
            throw ProblemException.Conflict(ProblemTypes.NotEditable,
                "While the event is published, ticket types only accept a higher capacity or a later end of sales.",
                new Dictionary<string, object?> { ["fields"] = problems.ToArray() });
        }
    }

    private static void CheckSalesWindow(Event ev, TicketTypeCommand command)
    {
        if (command.SalesEndsAt is { } end && ev.EndsAt is { } eventEnd && end > eventEnd)
        {
            throw ProblemException.Validation("salesEndsAt", "Sales must end no later than the event ends.");
        }
    }

    private async Task<string> CheckCurrencyAsync(string? currency, CancellationToken ct)
    {
        var platform = await settings.DefaultCurrencyAsync(ct);
        if (string.IsNullOrWhiteSpace(currency))
        {
            return platform;
        }

        if (!string.Equals(currency.Trim(), platform, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProblemException(422, ProblemTypes.CurrencyNotAllowed,
                $"Ticket prices must be in the platform currency ({platform}).",
                new Dictionary<string, object?> { ["currency"] = platform });
        }

        return platform;
    }

    private async Task<TicketType> FindAsync(Guid eventId, Guid id, bool track, CancellationToken ct)
    {
        var query = track ? db.TicketTypes : db.TicketTypes.AsNoTracking();
        return await query.FirstOrDefaultAsync(t => t.Id == id && t.EventId == eventId, ct)
               ?? throw ProblemException.NotFound("The ticket type does not exist.");
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw EventService.PreconditionFailed();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_ticket_types_event_id_name"))
        {
            throw ProblemException.Conflict(ProblemTypes.DuplicateName, "This event already has a ticket type with that name.");
        }
    }

    private static ProblemException NotEditable(EventStatus status) => ProblemException.Conflict(ProblemTypes.NotEditable,
        $"Ticket types cannot be changed while the event is {status}.", new Dictionary<string, object?> { ["eventStatus"] = status.ToString() });
}
