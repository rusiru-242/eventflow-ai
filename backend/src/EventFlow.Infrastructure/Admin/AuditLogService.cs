using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Attendance;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Admin;

/// <summary>
/// Read access to <c>audit_logs</c> (audit.read). Nothing secret is ever written there (AuditInterceptor, AuditWriter),
/// so rows are returned as they are. Exports are limited to a date range, streamed and themselves audited.
/// </summary>
public sealed class AuditLogService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit, IOptions<AuditOptions> options)
{
    public const string ExportedAction = "audit.exported";

    private const string ExportHeader =
        "Occurred at (UTC),Actor type,Actor id,Actor,Action,Entity type,Entity id,Changes,IP address,Correlation id\r\n";

    public async Task<PagedResponse<AuditLogItem>> ListAsync(AuditLogQuery filter, PageRequest page, bool ascending, CancellationToken ct)
    {
        var query = Filtered(filter);
        var total = await query.CountAsync(ct);
        var ordered = ascending
            ? query.OrderBy(a => a.OccurredAt).ThenBy(a => a.Id)
            : query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id);
        var rows = await ordered.Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return PagedResponse<AuditLogItem>.Create(await ToItemsAsync(rows, ct), page, total);
    }

    /// <summary>The newest rows, for the overview.</summary>
    public async Task<IReadOnlyList<AuditLogItem>> RecentAsync(int count, CancellationToken ct) =>
        await ToItemsAsync(await db.AuditLogs.AsNoTracking().OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Take(count).ToListAsync(ct), ct);

    public async Task<AuditLogDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct)
                  ?? throw ProblemException.NotFound("The audit entry does not exist.");
        var names = await NamesAsync([row.ActorId], ct);
        using var changes = JsonDocument.Parse(row.Changes);
        return new AuditLogDetail(row.Id, row.OccurredAt, row.ActorId, Name(names, row.ActorId), row.ActorType, row.Action,
            row.EntityType, row.EntityId, changes.RootElement.Clone(), row.IpAddress?.ToString(), row.CorrelationId);
    }

    /// <summary>Checks the range and writes the <c>audit.exported</c> row; then <see cref="ExportAsync"/> streams.</summary>
    public async Task BeginExportAsync(AuditLogQuery filter, CancellationToken ct)
    {
        if (filter.From is not { } from || filter.To is not { } to || to <= from)
        {
            throw ProblemException.Validation("from", "An export needs from and to, with to after from.");
        }

        var max = options.Value.MaxExportDays;
        if (to - from > TimeSpan.FromDays(max))
        {
            throw ProblemException.Validation("to", $"An export covers at most {max} days.");
        }

        audit.Add(ExportedAction, "AuditLog", "export", currentUser.UserId, new
        {
            from, to, filter.ActorId, actorType = filter.ActorType?.ToString(), filter.Action, filter.EntityType, filter.EntityId,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>CSV (UTF-8 with BOM, CRLF), oldest first, read in batches and written line by line.</summary>
    public async IAsyncEnumerable<string> ExportAsync(AuditLogQuery filter, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return "﻿" + ExportHeader;
        var names = new Dictionary<Guid, string>();
        var line = new StringBuilder();
        const int batch = 1000;
        for (var skip = 0; ; skip += batch)
        {
            var rows = await Filtered(filter).OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).Skip(skip).Take(batch).ToListAsync(ct);
            var missing = rows.Where(r => r.ActorId is { } id && !names.ContainsKey(id)).Select(r => r.ActorId).ToList();
            foreach (var (id, name) in await NamesAsync(missing, ct))
            {
                names[id] = name;
            }

            foreach (var r in rows)
            {
                string[] cells =
                [
                    r.OccurredAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), r.ActorType.ToString(),
                    r.ActorId?.ToString() ?? "", Name(names, r.ActorId) ?? "", r.Action, r.EntityType, r.EntityId, r.Changes,
                    r.IpAddress?.ToString() ?? "", r.CorrelationId ?? "",
                ];
                line.Clear();
                line.AppendJoin(',', cells.Select(AttendeeExportService.Cell)).Append("\r\n");
                yield return line.ToString();
            }

            if (rows.Count < batch)
            {
                yield break;
            }
        }
    }

    private IQueryable<AuditLog> Filtered(AuditLogQuery f)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (f.ActorId is { } actor)
        {
            query = query.Where(a => a.ActorId == actor);
        }

        if (f.ActorType is { } actorType)
        {
            query = query.Where(a => a.ActorType == actorType);
        }

        if (!string.IsNullOrWhiteSpace(f.Action))
        {
            var action = f.Action.Trim();
            query = query.Where(a => a.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(f.EntityType))
        {
            var entityType = f.EntityType.Trim();
            query = query.Where(a => a.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(f.EntityId))
        {
            var entityId = f.EntityId.Trim();
            query = query.Where(a => a.EntityId == entityId);
        }

        if (f.From is { } from)
        {
            query = query.Where(a => a.OccurredAt >= from);
        }

        if (f.To is { } to)
        {
            query = query.Where(a => a.OccurredAt < to);
        }

        return query;
    }

    private async Task<IReadOnlyList<AuditLogItem>> ToItemsAsync(IReadOnlyList<AuditLog> rows, CancellationToken ct)
    {
        var names = await NamesAsync(rows.Select(r => r.ActorId).ToList(), ct);
        return [.. rows.Select(r => new AuditLogItem(r.Id, r.OccurredAt, r.ActorId, Name(names, r.ActorId), r.ActorType, r.Action,
            r.EntityType, r.EntityId))];
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0
            ? []
            : await db.UserProfiles.IgnoreQueryFilters().AsNoTracking().Where(p => wanted.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, p => (p.FirstName + " " + p.LastName).Trim(), ct);
    }

    private static string? Name(IReadOnlyDictionary<Guid, string> names, Guid? id) => id is { } key ? names.GetValueOrDefault(key) : null;
}
