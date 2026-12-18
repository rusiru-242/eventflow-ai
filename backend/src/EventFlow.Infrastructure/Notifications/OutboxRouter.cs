using System.Globalization;
using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>One notification for one user, before preferences are applied.</summary>
internal sealed record PlannedNotification(Guid UserId, string Title, string Body, string? Link, IReadOnlyDictionary<string, object?> Data);

/// <summary>
/// Maps an outbox message to its recipients and text (the handler map of docs/SYSTEM_ARCHITECTURE.md). Read-only: the
/// dispatcher writes the rows. Returns null for a type it does not know, which the dispatcher marks failed.
/// </summary>
internal sealed class OutboxRouter(EventFlowDbContext db)
{
    private sealed record EventInfo(Guid Id, string Title, Guid OrganizerId, DateTime? StartsAt, string TimeZone);

    public async Task<IReadOnlyList<PlannedNotification>?> RouteAsync(string type, string payload, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(payload);
        var p = document.RootElement;
        var ev = Guid(p, "eventId") is { } eventId ? await EventAsync(eventId, ct) : null;
        var title = ev?.Title ?? "your event";
        var when = ev is null ? "" : When(ev);

        switch (type)
        {
            case OutboxTypes.AiProposalReady:
            {
                var runId = Guid(p, "runId");
                var planned = new List<PlannedNotification>(One(ev?.OrganizerId, $"AI proposal ready: {title}",
                    $"The AI planning run for {title} produced a proposal. It is demo output and nothing has been booked.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/proposal", p));
                var approvers = (await UsersWithPermissionAsync(Permissions.Approvals.DecideAssigned, ct))
                    .Union(await UsersWithPermissionAsync(Permissions.Approvals.Override, ct))
                    .Where(id => id != ev?.OrganizerId).ToList();
                planned.AddRange(Many(approvers, $"AI proposal ready: {title}",
                    $"A planning proposal for {title} can be read. It is demo output and nothing has been booked.",
                    runId is null ? "/admin/ai-workflows" : $"/admin/ai-workflows/{runId}", p));
                return planned;
            }

            case OutboxTypes.AiProposalInvalid:
            {
                var kind = Text(p, "kind");
                var venue = kind == AiRunKinds.VenueSearch;
                var resource = kind == AiRunKinds.ResourceSearch;
                if (kind == AiWorkflowKinds.BudgetCheck)
                {
                    return One(ev?.OrganizerId, $"AI budget advice not usable: {title}",
                        $"The AI advice on the budget of {title} failed the checks and was not used. The rule-based check is still there.",
                        ev is null ? null : $"/organizer/events/{ev.Id}/budget-check", p);
                }

                return One(ev?.OrganizerId,
                    venue ? $"AI venue ranking not usable: {title}" : resource ? $"AI equipment list not usable: {title}" : $"AI proposal not usable: {title}",
                    venue
                        ? $"The AI ranking of venues for {title} failed the checks and was not used. The rule-based list is still there."
                        : resource
                            ? $"The AI equipment list for {title} failed the checks and was not used. The rule-based list is still there."
                            : $"The AI planning proposal for {title} failed the checks and was not applied. Open it to see which ones.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/{(venue ? "find-venue" : resource ? "find-equipment" : "proposal")}", p);
            }

            case OutboxTypes.AiVenueShortlistReady:
                return One(ev?.OrganizerId, $"AI venue shortlist ready: {title}",
                    $"The AI-assisted venue shortlist for {title} is ready to review. Nothing is held until you place a hold.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/find-venue", p);

            case OutboxTypes.AiBudgetAdviceReady:
                return One(ev?.OrganizerId, $"AI budget advice ready: {title}",
                    $"The AI-assisted explanation of the budget rules for {title} is ready. The rule results stay the only verdict, and nothing changes until you apply a fix.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/budget-check", p);

            case OutboxTypes.AiRunFailed:
            {
                var kind = Text(p, "kind");
                var label = kind switch
                {
                    AiRunKinds.VenueSearch => "venue",
                    AiRunKinds.ResourceSearch => "equipment",
                    AiWorkflowKinds.BudgetCheck => "budget",
                    _ => "planning",
                };
                var tab = kind switch
                {
                    AiRunKinds.VenueSearch => "find-venue",
                    AiRunKinds.ResourceSearch => "find-equipment",
                    AiWorkflowKinds.BudgetCheck => "budget-check",
                    _ => "proposal",
                };
                return One(ev?.OrganizerId, $"AI {label} run did not finish: {title}",
                    $"The AI {label} run for {title} did not finish. The rule-based result is still there and you can try again later.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/{tab}", p);
            }

            case OutboxTypes.AiResourceProposalReady:
                return One(ev?.OrganizerId, $"AI equipment list ready: {title}",
                    $"The AI-assisted equipment list for {title} is ready to review. Nothing is held until you request an allocation.",
                    ev is null ? null : $"/organizer/events/{ev.Id}/find-equipment", p);

            case OutboxTypes.EventCancelled:
            {
                var waitlist = Text(p, "kind") == "waitlist";
                return One(Guid(p, "userId"), $"Event cancelled: {title}",
                    waitlist
                        ? $"{title}{when} has been cancelled, so your place on its waitlist has been removed."
                        : $"{title}{when} has been cancelled. Your registration and ticket are no longer valid.",
                    "/app/registrations", p);
            }

            case OutboxTypes.RegistrationCancelled:
                return One(Guid(p, "userId"), $"Registration cancelled: {title}",
                    $"Your registration for {title}{when} has been cancelled.", "/app/registrations", p);

            case OutboxTypes.RegistrationPromoted:
                return One(Guid(p, "userId"), $"You have a seat: {title}",
                    $"A seat opened up for {title}{when}. Your waitlist place is now a registration and your ticket is ready.",
                    "/app/tickets", p);

            case OutboxTypes.ReservationHeld:
            {
                var venue = await VenueAsync(Guid(p, "venueId"), ct);
                List<Guid> recipients = venue?.ManagerId is { } manager
                    ? [manager]
                    : await UsersWithPermissionAsync(Permissions.Reservations.Confirm, ct);
                return Many(recipients, $"Venue hold to confirm: {venue?.Name ?? "a venue"}",
                    $"{title} holds {venue?.Name ?? "a venue"} for {Window(p, ev)}. Confirm or release the hold before it expires.",
                    "/admin/venues", p);
            }

            case OutboxTypes.ReservationConfirmed:
            case OutboxTypes.ReservationReleased:
            case OutboxTypes.ReservationExpired:
            case OutboxTypes.ReservationCancelled:
            {
                var venue = await VenueAsync(Guid(p, "venueId"), ct);
                var (verb, detail) = type switch
                {
                    OutboxTypes.ReservationConfirmed => ("confirmed", "The venue is booked for your event."),
                    OutboxTypes.ReservationExpired => ("expired", "The hold ran out before it was confirmed; hold the venue again if you still need it."),
                    OutboxTypes.ReservationCancelled => ("cancelled", "The event was cancelled, so the venue booking ended."),
                    _ => ("released", "The venue is no longer held for your event."),
                };
                return One(ev?.OrganizerId, $"Venue {verb}: {venue?.Name ?? "venue"}", $"{venue?.Name ?? "The venue"} for {title}: {detail}",
                    EventLink(ev), p);
            }

            case OutboxTypes.AllocationHeld:
            {
                var item = await EquipmentNameAsync(Guid(p, "equipmentId"), ct);
                var quantity = Int(p, "quantity");
                return Many(await UsersWithPermissionAsync(Permissions.Allocations.Confirm, ct), $"Equipment hold to confirm: {item}",
                    $"{title} holds {quantity} × {item} for {Window(p, ev)}. Confirm or release the hold before it expires.",
                    "/admin/resources", p);
            }

            case OutboxTypes.AllocationConfirmed:
            case OutboxTypes.AllocationReleased:
            case OutboxTypes.AllocationExpired:
            {
                var item = await EquipmentNameAsync(Guid(p, "equipmentId"), ct);
                var verb = type switch
                {
                    OutboxTypes.AllocationConfirmed => "confirmed",
                    OutboxTypes.AllocationExpired => "expired",
                    _ => "released",
                };
                return One(ev?.OrganizerId, $"Equipment {verb}: {item}",
                    $"{Int(p, "quantity")} × {item} for {title} was {verb}.", EventLink(ev), p);
            }

            case OutboxTypes.ApprovalRequested:
            case OutboxTypes.ApprovalReminder:
            {
                var reviewers = await UsersWithRoleAsync(Guid(p, "requiredRoleId"), ev?.OrganizerId, ct);
                var reminder = type == OutboxTypes.ApprovalReminder;
                return Many(reviewers,
                    reminder ? $"Reminder: {title} is waiting for approval" : $"Approval requested: {title}",
                    reminder
                        ? $"{title}{when} has been waiting for a decision since {Date(p, "pendingSince")}."
                        : $"{title}{when} was submitted for approval. Review its budget, venue and equipment and record a decision.",
                    "/admin/approvals", p);
            }

            case OutboxTypes.ApprovalDecided:
            {
                var decision = Text(p, "decision");
                var requestStatus = Text(p, "requestStatus");
                var (subject, body) = (decision, requestStatus) switch
                {
                    ("Reject", _) => ($"Rejected: {title}", $"{title} was rejected. Its venue and equipment holds were released."),
                    ("RequestChanges", _) => ($"Changes requested: {title}", $"A reviewer asked for changes to {title}. Edit it and submit it again."),
                    (_, "Approved") => ($"Approved: {title}", $"{title} was approved. Confirm its holds, then schedule it."),
                    _ => ($"Approval recorded: {title}", $"A reviewer approved {title}; more approvals are needed."),
                };
                return One(ev?.OrganizerId, subject, body, ev is null ? null : $"/organizer/events/{ev.Id}/approvals", p);
            }

            case OutboxTypes.EventScheduled:
                return One(ev?.OrganizerId, $"Scheduled: {title}",
                    $"{title}{when} is scheduled and its budget is locked. Add ticket types and publish it when you are ready.",
                    EventLink(ev), p);

            case OutboxTypes.ResourceShortageDetected:
                return await ShortageAsync(p, ct);

            default:
                return null;
        }
    }

    /// <summary>
    /// Resource managers (everyone who confirms allocations) get one note about the item; the organizer of each affected
    /// event gets one about their own event, unless they already got the manager's note.
    /// </summary>
    private async Task<IReadOnlyList<PlannedNotification>> ShortageAsync(JsonElement p, CancellationToken ct)
    {
        var item = await EquipmentNameAsync(Guid(p, "equipmentId"), ct);
        var shortfall = Int(p, "shortfall");
        var window = Window(p, null);
        var eventIds = p.TryGetProperty("eventIds", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Select(i => i.GetGuid()).ToList()
            : [];
        var managers = await UsersWithPermissionAsync(Permissions.Allocations.Confirm, ct);
        var planned = Many(managers, $"Equipment shortage: {item}",
            $"Demand for {item} is now up to {shortfall} more than the stock between {window}. {eventIds.Count} event(s) are affected.",
            "/admin/resources/shortages", p).ToList();

        var events = await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => eventIds.Contains(e.Id))
            .OrderBy(e => e.StartsAt).ThenBy(e => e.Id)
            .Select(e => new EventInfo(e.Id, e.Title, e.OrganizerId, e.StartsAt, e.TimeZone))
            .ToListAsync(ct);
        foreach (var organizer in events.GroupBy(e => e.OrganizerId).Where(g => !managers.Contains(g.Key)))
        {
            var first = organizer.First();
            var others = organizer.Count() > 1 ? $" and {organizer.Count() - 1} more of your events" : "";
            var link = $"/organizer/events/{first.Id}/resources";
            var data = Data(p, link);
            data["eventId"] = first.Id.ToString();
            planned.Add(new PlannedNotification(organizer.Key, $"Equipment shortage: {first.Title}",
                $"There is not enough {item} for {first.Title}{others}. Check the equipment with the resource manager.", link, data));
        }

        return planned;
    }

    private static IReadOnlyList<PlannedNotification> One(Guid? userId, string title, string body, string? link, JsonElement payload) =>
        userId is { } id ? [new PlannedNotification(id, title, body, link, Data(payload, link))] : [];

    private static IReadOnlyList<PlannedNotification> Many(
        IEnumerable<Guid> users, string title, string body, string? link, JsonElement payload) =>
        [.. users.Distinct().Select(u => new PlannedNotification(u, title, body, link, Data(payload, link)))];

    /// <summary>Deep-link ids only (every <c>…Id</c> of the payload) plus the link; never free text.</summary>
    private static Dictionary<string, object?> Data(JsonElement payload, string? link)
    {
        var data = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in payload.EnumerateObject())
        {
            if (property.Name.EndsWith("Id", StringComparison.Ordinal) && property.Value.ValueKind == JsonValueKind.String)
            {
                data[property.Name] = property.Value.GetString();
            }
        }

        if (link is not null)
        {
            data["link"] = link;
        }

        return data;
    }

    private static string? EventLink(EventInfo? ev) => ev is null ? null : $"/organizer/events/{ev.Id}";

    private async Task<EventInfo?> EventAsync(Guid id, CancellationToken ct) =>
        await db.Events.IgnoreQueryFilters().AsNoTracking().Where(e => e.Id == id)
            .Select(e => new EventInfo(e.Id, e.Title, e.OrganizerId, e.StartsAt, e.TimeZone))
            .FirstOrDefaultAsync(ct);

    private async Task<(string Name, Guid? ManagerId)?> VenueAsync(Guid? id, CancellationToken ct)
    {
        if (id is null)
        {
            return null;
        }

        var venue = await db.Venues.IgnoreQueryFilters().AsNoTracking().Where(v => v.Id == id)
            .Select(v => new { v.Name, v.ManagerId }).FirstOrDefaultAsync(ct);
        return venue is null ? null : (venue.Name, venue.ManagerId);
    }

    private async Task<string> EquipmentNameAsync(Guid? id, CancellationToken ct) =>
        id is null
            ? "equipment"
            : await db.Equipment.IgnoreQueryFilters().AsNoTracking().Where(e => e.Id == id).Select(e => e.Name).FirstOrDefaultAsync(ct)
              ?? "equipment";

    private async Task<List<Guid>> UsersWithPermissionAsync(string permission, CancellationToken ct) =>
        await (from ur in db.UserRoles.AsNoTracking()
               join rp in db.RolePermissions on ur.RoleId equals rp.RoleId
               join perm in db.Permissions on rp.PermissionId equals perm.Id
               where perm.Code == permission
               select ur.UserId).Distinct().ToListAsync(ct);

    /// <summary>Everyone holding the role, except the event's organizer (separation of duties).</summary>
    private async Task<List<Guid>> UsersWithRoleAsync(Guid? roleId, Guid? organizerId, CancellationToken ct) =>
        roleId is null
            ? []
            : await db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == roleId && ur.UserId != organizerId)
                .Select(ur => ur.UserId).Distinct().ToListAsync(ct);

    private static Guid? Guid(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && System.Guid.TryParse(v.GetString(), out var g) ? g : null;

    private static string? Text(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Int(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64().ToString(CultureInfo.InvariantCulture) : "?";

    private static DateTime? Utc(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String &&
        DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;

    private static string Date(JsonElement p, string name) => Utc(p, name) is { } d ? Format(d, "UTC") : "earlier";

    /// <summary>" on Sat 1 Mar 2027, 19:00 (Asia/Colombo)" in the event's own time zone, or "" without dates.</summary>
    private static string When(EventInfo ev) => ev.StartsAt is { } start ? $" on {Format(start, ev.TimeZone)}" : "";

    private static string Window(JsonElement p, EventInfo? ev)
    {
        var zone = ev?.TimeZone ?? "UTC";
        return Utc(p, "from") is { } from && Utc(p, "to") is { } to ? $"{Format(from, zone)} – {Format(to, zone)}" : "its window";
    }

    internal static string Format(DateTime utc, string timeZone)
    {
        var zone = TimeZoneInfo.Utc;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = "UTC";
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return local.ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + $" ({timeZone})";
    }
}
