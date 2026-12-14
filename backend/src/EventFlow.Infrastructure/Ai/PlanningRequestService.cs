using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>What the organizer asks the planning agents for (already validated by the API contract).</summary>
public sealed record PlanningRequestCommand(
    string Objectives, int ExpectedAttendance, TimeWindowDto? PreferredWindow, decimal? DurationHours, EventFormat Format,
    IReadOnlyList<string> RequiredVenueFeatures, IReadOnlyList<EquipmentWish> EquipmentWishes, decimal? BudgetLimit, string? Currency,
    string? Notes);

/// <summary>
/// Planning requests (AI contract v1). Saving one stores a new immutable <c>event_requests</c> version (max + 1 under
/// the event row lock), audited as <c>planning.request_saved</c>. With the AI service configured, a run is queued in the
/// same transaction (<c>aiStatus: queued</c>); otherwise nothing else happens (<c>not-enabled</c>). The event keeps its
/// status either way.
/// </summary>
public sealed class PlanningRequestService(
    EventFlowDbContext db, EventAccess access, PlatformSettings platform, AuditWriter audit, TimeProvider timeProvider,
    AiRunQueue runs)
{
    /// <summary>Statuses in which an organizer may (re)describe the event for the planners.</summary>
    public static readonly IReadOnlySet<EventStatus> PlannableStatuses = new HashSet<EventStatus>
    {
        EventStatus.Draft, EventStatus.ChangesRequested, EventStatus.PlanningFailed,
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>The JSON stored in <c>event_requests.requirements</c> (the other fields have their own columns).</summary>
    private sealed record StoredRequirements(
        decimal? DurationHours, EventFormat Format, IReadOnlyList<string> RequiredVenueFeatures, IReadOnlyList<EquipmentWish> EquipmentWishes,
        string? Notes);

    public async Task<PlanningRequestResult> SaveAsync(Guid eventId, PlanningRequestCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        // Own events only: planning.submit_own has no "any" counterpart.
        await access.LoadAsync(eventId, Permissions.Planning.SubmitOwn, null, track: false, ct);
        string? currency = null;
        if (command.BudgetLimit is not null)
        {
            var platformCurrency = await platform.DefaultCurrencyAsync(ct);
            currency = string.IsNullOrWhiteSpace(command.Currency) ? platformCurrency : command.Currency.Trim().ToUpperInvariant();
            if (!string.Equals(currency, platformCurrency, StringComparison.Ordinal))
            {
                throw new ProblemException(422, ProblemTypes.CurrencyNotAllowed,
                    $"The budget limit must be in the platform currency ({platformCurrency}).",
                    new Dictionary<string, object?> { ["currency"] = platformCurrency });
            }
        }

        var saved = await db.InTransactionAsync(async c =>
        {
            await LockOrder.LockEventAsync(db, eventId, c);
            var ev = await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, c)
                     ?? throw ProblemException.NotFound("The event does not exist.");
            if (!PlannableStatuses.Contains(ev.Status))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    $"A planning request can be saved while the event is Draft, ChangesRequested or PlanningFailed; this one is {ev.Status}.",
                    new Dictionary<string, object?> { ["eventStatus"] = ev.Status.ToString() });
            }

            var version = (await db.EventRequests.Where(r => r.EventId == eventId).MaxAsync(r => (int?)r.Version, c) ?? 0) + 1;
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var row = new EventRequest
            {
                EventId = eventId,
                Version = version,
                Objectives = command.Objectives.Trim(),
                Requirements = JsonSerializer.Serialize(new StoredRequirements(command.DurationHours, command.Format,
                    command.RequiredVenueFeatures, command.EquipmentWishes, command.Notes), Json),
                PreferredWindow = command.PreferredWindow is { } w ? new TimeWindow(w.From, w.To) : null,
                ExpectedAttendance = command.ExpectedAttendance,
                BudgetLimit = command.BudgetLimit,
                Currency = currency,
                SubmittedBy = access.UserId,
                SubmittedAt = now,
            };
            db.EventRequests.Add(row);
            audit.Add(EventAuditActions.PlanningRequestSaved, EventAuditActions.EventEntity, eventId.ToString(), access.UserId,
                new { eventRequestId = row.Id, version, aiStatus = runs.IsEnabled ? AiStatuses.Queued : AiStatuses.NotEnabled });
            await db.SaveChangesAsync(c);
            var run = runs.IsEnabled ? await runs.QueueAsync(eventId, row.Id, access.UserId, c) : null;
            return (Row: row, RunId: run?.Id);
        }, ct);

        return new PlanningRequestResult(
            ToResponse(saved.Row), saved.RunId is null ? AiStatuses.NotEnabled : AiStatuses.Queued, saved.RunId);
    }

    /// <summary>Every version, newest first (the event's organizer or events.read_any).</summary>
    public async Task<IReadOnlyList<EventRequestResponse>> ListAsync(Guid eventId, CancellationToken ct)
    {
        await access.ForReadAsync(eventId, ct);
        var rows = await db.EventRequests.AsNoTracking().Where(r => r.EventId == eventId)
            .OrderByDescending(r => r.Version).ToListAsync(ct);
        return [.. rows.Select(ToResponse)];
    }

    /// <summary>A stored version as the planners read it (no access check: the caller is the AI context service).</summary>
    internal EventRequestResponse ToContext(EventRequest row) => ToResponse(row);

    private static EventRequestResponse ToResponse(EventRequest row)
    {
        var stored = JsonSerializer.Deserialize<StoredRequirements>(row.Requirements, Json)
                     ?? new StoredRequirements(null, EventFormat.InPerson, [], [], null);
        var requirements = new PlanningRequirements(row.ExpectedAttendance,
            row.PreferredWindow is { } w ? new TimeWindowDto(w.Start, w.End) : null, stored.DurationHours, stored.Format,
            stored.RequiredVenueFeatures ?? [], stored.EquipmentWishes ?? [],
            row.BudgetLimit is { } limit ? Money.Format(limit) : null, row.Currency, stored.Notes);
        return new EventRequestResponse(row.Id, row.EventId, row.Version, row.Objectives, requirements, row.SubmittedBy, row.SubmittedAt);
    }
}
