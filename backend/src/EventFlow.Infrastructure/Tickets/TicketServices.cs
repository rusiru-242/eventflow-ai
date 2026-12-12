using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Tickets;

public sealed record TicketQrResponse(Guid TicketId, Guid EventId, TicketStatus Status, string Payload);

public sealed record CheckInResponse(Guid TicketId, string DisplayName, string TicketTypeName, DateTime CheckedInAt);

/// <summary>Issues the signed QR payload of a ticket to its owner. The client renders the image; the server stores none.</summary>
public sealed class TicketQrService(EventFlowDbContext db, ICurrentUserAccessor currentUser, QrTicketSigner signer)
{
    public async Task<TicketQrResponse> GetAsync(Guid ticketId, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        var ticket = await (
                from t in db.Tickets.AsNoTracking()
                join r in db.EventRegistrations on t.RegistrationId equals r.Id
                where t.Id == ticketId && r.UserId == userId
                select new { t.Id, r.EventId, t.Status, t.Code })
            .FirstOrDefaultAsync(ct) ?? throw ProblemException.NotFound("The ticket does not exist.");

        if (ticket.Status == TicketStatus.Cancelled)
        {
            throw ProblemException.Conflict(ProblemTypes.TicketNotValid, "This ticket was cancelled.");
        }

        return new TicketQrResponse(ticket.Id, ticket.EventId, ticket.Status, signer.Sign(ticket.Id, ticket.EventId, ticket.Code));
    }
}

/// <summary>
/// Door check-in. Verifies the signed payload in constant time, then in one transaction flips the ticket from Valid to
/// Used with a conditional UPDATE and inserts the <c>check_ins</c> row, so parallel scans of one ticket admit exactly
/// one person. Every scan is audited by outcome category; the payload and ticket code are never stored or logged.
/// </summary>
public sealed class CheckInService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, IResourceAuthorizer authorizer, QrTicketSigner signer,
    AuditWriter audit, IOptions<CheckInOptions> options, TimeProvider timeProvider)
{
    public static class Outcomes
    {
        public const string Accepted = "accepted";
        public const string Invalid = "invalid";
        public const string WrongEvent = "wrong_event";
        public const string NotValid = "not_valid";
        public const string WindowClosed = "window_closed";
        public const string Duplicate = "duplicate";
    }

    public async Task<CheckInResponse> ScanAsync(Guid eventId, string payload, string? deviceInfo, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");
        var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        // TODO(Phase 06): checkin.perform_any lets a VenueManager scan at every event. Phase 06 links events to venues
        // and should narrow it to events at the venues they manage (see CheckInTests.VenueManagerCanScanAnyEventForNow).
        if (ev is null || !authorizer.CanAccess(ev.OrganizerId, Permissions.Checkin.PerformOwnEvents, Permissions.Checkin.PerformAny))
        {
            throw ProblemException.NotFound("The event does not exist.");
        }

        Guid? ticketId = null;
        try
        {
            var result = await db.InTransactionAsync(async ct =>
            {
                if (!QrTicketSigner.TryParse(payload, out var parsed))
                {
                    throw Rejected(422, ProblemTypes.InvalidTicket, "The QR code is not a valid EventFlow ticket.", Outcomes.Invalid);
                }

                var ticket = await (
                        from t in db.Tickets.AsNoTracking()
                        join r in db.EventRegistrations on t.RegistrationId equals r.Id
                        join tt in db.TicketTypes on r.TicketTypeId equals tt.Id
                        join p in db.UserProfiles on r.UserId equals p.UserId
                        where t.Id == parsed.TicketId
                        select new
                        {
                            t.Id, t.Code, t.Status, r.EventId, RegistrationStatus = r.Status, TicketTypeName = tt.Name,
                            DisplayName = p.FirstName + " " + p.LastName,
                        })
                    .FirstOrDefaultAsync(ct);

                // Unknown ticket, forged MAC or a payload that does not match the ticket's event: all just "invalid".
                if (ticket is null || ticket.EventId != parsed.EventId || !signer.Verify(parsed, ticket.Code))
                {
                    throw Rejected(422, ProblemTypes.InvalidTicket, "The QR code is not a valid EventFlow ticket.", Outcomes.Invalid);
                }

                ticketId = ticket.Id;
                if (ticket.EventId != eventId)
                {
                    throw Rejected(422, ProblemTypes.WrongEvent, "This ticket is for a different event.", Outcomes.WrongEvent);
                }

                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (ev.Status != EventStatus.Published || ev.StartsAt is not { } startsAt || ev.EndsAt is not { } endsAt
                    || now < startsAt.AddMinutes(-options.Value.OpensMinutesBeforeStart)
                    || now > endsAt.AddMinutes(options.Value.ClosesMinutesAfterEnd))
                {
                    throw Rejected(409, ProblemTypes.CheckInWindowClosed, "Check-in is not open for this event right now.",
                        Outcomes.WindowClosed);
                }

                if (ticket.RegistrationStatus != RegistrationStatus.Registered)
                {
                    throw Rejected(409, ProblemTypes.TicketNotValid, "This ticket is not valid.", Outcomes.NotValid);
                }

                var flipped = await db.Database.ExecuteSqlAsync(
                    $"""
                     UPDATE tickets SET status = 'Used', updated_at = {now}, updated_by = {userId}
                      WHERE id = {ticket.Id} AND status = 'Valid'
                     """, ct);
                if (flipped != 1)
                {
                    var first = await db.CheckIns.AsNoTracking().Where(c => c.TicketId == ticket.Id)
                        .Select(c => (DateTime?)c.CheckedInAt).FirstOrDefaultAsync(ct);
                    throw first is { } at
                        ? Rejected(409, ProblemTypes.DuplicateCheckIn, "This ticket was already checked in.", Outcomes.Duplicate,
                            new Dictionary<string, object?> { ["checkedInAt"] = at })
                        : Rejected(409, ProblemTypes.TicketNotValid, "This ticket is not valid.", Outcomes.NotValid);
                }

                db.CheckIns.Add(new CheckIn
                {
                    TicketId = ticket.Id, CheckedInAt = now, CheckedInBy = userId,
                    DeviceInfo = string.IsNullOrWhiteSpace(deviceInfo) ? null : deviceInfo.Trim(),
                });
                audit.Add(EventAuditActions.CheckInScan, EventAuditActions.TicketEntity, ticket.Id.ToString(), userId,
                    new { eventId, outcome = Outcomes.Accepted });
                await db.SaveChangesAsync(ct);
                return new CheckInResponse(ticket.Id, ticket.DisplayName, ticket.TicketTypeName, now);
            }, cancellationToken);
            return result;
        }
        catch (ScanRejectedException rejected)
        {
            // The transaction rolled back; record the failed scan on its own.
            db.ChangeTracker.Clear();
            audit.Add(EventAuditActions.CheckInScan, EventAuditActions.TicketEntity, ticketId?.ToString() ?? "unknown", userId,
                new { eventId, outcome = rejected.Outcome });
            await db.SaveChangesAsync(CancellationToken.None);
            throw rejected.Problem;
        }
    }

    private static ScanRejectedException Rejected(
        int status, string slug, string title, string outcome, IReadOnlyDictionary<string, object?>? extensions = null) =>
        new(new ProblemException(status, slug, title, extensions), outcome);

    private sealed class ScanRejectedException(ProblemException problem, string outcome) : Exception(problem.Message)
    {
        public ProblemException Problem { get; } = problem;

        public string Outcome { get; } = outcome;
    }
}
