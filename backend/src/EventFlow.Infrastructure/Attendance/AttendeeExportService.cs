using System.Globalization;
using System.Text;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Attendance;

public sealed record AttendeeExport(string FileName, byte[] Content, int Rows, bool IncludesEmail);

/// <summary>
/// GET /events/{id}/attendees/export: the event's registrations as CSV (UTF-8 with BOM, CRLF, RFC 4180 quoting).
/// <para>
/// Columns: name, ticket type, status, registered at, checked in at (UTC, ISO 8601). The e-mail column is added only for
/// callers with <c>attendees.read_any</c>; an organizer's own export carries no addresses. Every export writes an
/// <c>attendees.exported</c> audit row (event, row count, whether e-mails were included), never the data itself.
/// Cells that a spreadsheet would run as a formula (<c>= + - @</c>, tab, CR) are prefixed with an apostrophe.
/// </para>
/// </summary>
public sealed class AttendeeExportService(
    EventFlowDbContext db, EventAccess access, ICurrentUserAccessor currentUser, AuditWriter audit)
{
    public async Task<AttendeeExport> ExportAsync(Guid eventId, CancellationToken ct)
    {
        var ev = await access.LoadAsync(eventId, Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny, track: false, ct);
        var includeEmail = currentUser.HasPermission(Permissions.Attendees.ReadAny);

        var rows = await (
                from r in db.EventRegistrations.AsNoTracking()
                join u in db.Users on r.UserId equals u.Id
                join p in db.UserProfiles on r.UserId equals p.UserId
                join tt in db.TicketTypes on r.TicketTypeId equals tt.Id
                join t in db.Tickets on r.Id equals t.RegistrationId into tickets
                from t in tickets.DefaultIfEmpty()
                join c in db.CheckIns on t.Id equals c.TicketId into checkIns
                from c in checkIns.DefaultIfEmpty()
                where r.EventId == eventId
                orderby p.LastName, p.FirstName, r.Id
                select new
                {
                    p.FirstName, p.LastName, u.Email, TicketType = tt.Name, r.Status, r.RegisteredAt,
                    CheckedInAt = (DateTime?)c.CheckedInAt,
                })
            .ToListAsync(ct);

        var csv = new StringBuilder();
        var header = new List<string> { "Name" };
        if (includeEmail)
        {
            header.Add("Email");
        }

        header.AddRange(["Ticket type", "Status", "Registered at (UTC)", "Checked in at (UTC)"]);
        AppendRow(csv, header);
        foreach (var row in rows)
        {
            var cells = new List<string> { $"{row.FirstName} {row.LastName}".Trim() };
            if (includeEmail)
            {
                cells.Add(row.Email ?? "");
            }

            cells.AddRange([row.TicketType, row.Status.ToString(), Utc(row.RegisteredAt), row.CheckedInAt is { } at ? Utc(at) : ""]);
            AppendRow(csv, cells);
        }

        audit.Add(EventAuditActions.AttendeesExported, EventAuditActions.EventEntity, eventId.ToString(), currentUser.UserId,
            new { rows = rows.Count, includesEmail = includeEmail });
        await db.SaveChangesAsync(ct);

        var content = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return new AttendeeExport($"attendees-{ev.Slug}.csv", content, rows.Count, includeEmail);
    }

    private static void AppendRow(StringBuilder csv, IEnumerable<string> cells)
    {
        csv.Append(string.Join(',', cells.Select(Cell)));
        csv.Append("\r\n");
    }

    /// <summary>Neutralizes spreadsheet formulas, then quotes the cell when it holds a comma, quote or line break.</summary>
    internal static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
    }

    private static string Utc(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
