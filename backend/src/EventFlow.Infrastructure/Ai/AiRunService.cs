using System.Text.Json;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// Runs as people see them. Organizers see the runs of their own events; <c>ai.monitor</c> and <c>proposals.read_any</c>
/// see all. A run you may not see answers 404.
/// </summary>
public sealed class AiRunService(
    EventFlowDbContext db, ICurrentUserAccessor currentUser, AiRunQueue queue, AuditWriter audit, TimeProvider timeProvider)
{
    public static readonly string[] SortFields = ["createdAt", "finishedAt"];

    private Guid UserId => currentUser.UserId ?? throw new InvalidOperationException("No authenticated user.");

    private bool SeesAll =>
        currentUser.HasPermission(Permissions.Ai.Monitor) || currentUser.HasPermission(Permissions.Proposals.ReadAny);

    public async Task<PagedResponse<AiRunSummary>> ListAsync(
        AiWorkflowStatus? status, Guid? eventId, PageRequest page, SortRequest sort, CancellationToken ct, string? kind = null)
    {
        var query = Visible(SeesAll);
        if (kind is not null)
        {
            if (kind is not (AiRunKinds.Planning or AiRunKinds.VenueSearch))
            {
                throw ProblemException.Validation("kind", "The kind must be planning or venue_search.");
            }

            var venueRuns = VenueRuns.VenueRunIds(db);
            query = kind == AiRunKinds.VenueSearch
                ? query.Where(x => venueRuns.Contains(x.Run.Id))
                : query.Where(x => !venueRuns.Contains(x.Run.Id));
        }

        if (status is { } wanted)
        {
            query = query.Where(x => x.Run.Status == wanted);
        }

        if (eventId is { } id)
        {
            query = query.Where(x => x.Run.EventId == id);
        }

        var total = await query.CountAsync(ct);
        query = (sort.Field.ToLowerInvariant(), sort.Descending) switch
        {
            ("finishedat", false) => query.OrderBy(x => x.Run.FinishedAt).ThenBy(x => x.Run.Id),
            ("finishedat", true) => query.OrderByDescending(x => x.Run.FinishedAt).ThenByDescending(x => x.Run.Id),
            (_, false) => query.OrderBy(x => x.Run.CreatedAt).ThenBy(x => x.Run.Id),
            _ => query.OrderByDescending(x => x.Run.CreatedAt).ThenByDescending(x => x.Run.Id),
        };
        var rows = await query.Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.Run.Id).ToList();
        var proposals = await db.AiProposals.AsNoTracking().Where(p => ids.Contains(p.WorkflowId))
            .Select(p => new { p.WorkflowId, p.Id }).ToListAsync(ct);
        var byRun = proposals.ToLookup(p => p.WorkflowId, p => (Guid?)p.Id);
        var venue = await VenueRuns.VenueRunIdsAsync(db, ids, ct);
        return PagedResponse<AiRunSummary>.Create(
            [.. rows.Select(r => Summary(r.Run, r.Title, byRun[r.Run.Id].FirstOrDefault(), venue.Contains(r.Run.Id)))], page, total);
    }

    public async Task<AiRunDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Visible(SeesAll).FirstOrDefaultAsync(x => x.Run.Id == id, ct) ?? throw RunNotFound();
        var proposals = await ProposalsAsync(id, ct);
        var mayAct = currentUser.HasPermission(Permissions.Ai.Monitor) ||
                     (row.OrganizerId == currentUser.UserId && currentUser.HasPermission(Permissions.Planning.SubmitOwn));
        return new AiRunDetail(
            Summary(row.Run, row.Title, proposals.Count > 0 ? proposals[0].Id : null, (await VenueRuns.VenueRunIdsAsync(db, [id], ct)).Count > 0),
            await StepsAsync(id, ct), proposals,
            CanCancel: mayAct && row.Run.IsActive,
            CanRetry: mayAct && row.Run.Status == AiWorkflowStatus.Failed && queue.IsEnabled);
    }

    /// <summary>The contract v1 shape of a run (GET /ai/workflows/{id}).</summary>
    public async Task<AiWorkflowResponse> GetWorkflowAsync(Guid id, CancellationToken ct)
    {
        var run = (await Visible(SeesAll).FirstOrDefaultAsync(x => x.Run.Id == id, ct) ?? throw RunNotFound()).Run;
        var proposalId = await db.AiProposals.AsNoTracking().Where(p => p.WorkflowId == id)
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        return new AiWorkflowResponse(run.Id, run.EventId, run.EventRequestId, run.Status, run.CreatedAt, run.StartedAt,
            run.FinishedAt, run.Error, proposalId);
    }

    public async Task<IReadOnlyList<AiWorkflowStepResponse>> ListStepsAsync(Guid id, CancellationToken ct)
    {
        if (!await Visible(SeesAll).AnyAsync(x => x.Run.Id == id, ct))
        {
            throw RunNotFound();
        }

        return await StepsAsync(id, ct);
    }

    public async Task<AiRunDetail> CancelAsync(Guid id, CancellationToken ct)
    {
        await ChangeAsync(id, (run, now) =>
        {
            if (!run.IsActive)
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState,
                    $"Only a queued or running run can be cancelled; this one is {run.Status}.");
            }

            run.Cancel(now);
            audit.Add(AiAuditActions.RunCancelled, AiAuditActions.RunEntity, run.Id.ToString(), UserId, new { run.EventId });
            return Task.CompletedTask;
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<AiRunDetail> RetryAsync(Guid id, CancellationToken ct)
    {
        await ChangeAsync(id, async (run, now) =>
        {
            if (!queue.IsEnabled)
            {
                throw new ProblemException(501, ProblemTypes.AiNotEnabled, "The AI service is not configured.");
            }

            if (run.Status != AiWorkflowStatus.Failed)
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState, $"Only a failed run can be retried; this one is {run.Status}.");
            }

            if (await db.AiWorkflows.AnyAsync(w => w.EventId == run.EventId && w.Id != run.Id &&
                    (w.Status == AiWorkflowStatus.Queued || w.Status == AiWorkflowStatus.Running), ct))
            {
                throw ProblemException.Conflict(ProblemTypes.InvalidState, "This event already has a newer run in progress.");
            }

            run.Retry(queue.Dispatch(run.Id, now));
            foreach (var step in await db.AiWorkflowSteps.Where(s => s.WorkflowId == run.Id).ToListAsync(ct))
            {
                step.Status = AiStepStatus.Pending;
                step.StartedAt = null;
                step.FinishedAt = null;
                step.Error = null;
            }

            audit.Add(AiAuditActions.RunRetried, AiAuditActions.RunEntity, run.Id.ToString(), UserId, new { run.EventId });
        }, ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Changes a run the caller may act on (own events, or any with ai.monitor), under the event and run locks.</summary>
    private async Task ChangeAsync(Guid id, Func<AiWorkflow, DateTime, Task> change, CancellationToken ct)
    {
        var all = currentUser.HasPermission(Permissions.Ai.Monitor);
        var eventId = await Visible(all).Where(x => x.Run.Id == id).Select(x => (Guid?)x.Run.EventId).FirstOrDefaultAsync(ct)
                      ?? throw RunNotFound();
        await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear(); // the execution strategy may retry the whole transaction
            await LockOrder.LockEventAsync(db, eventId, c);
            var run = await AiRunRows.LockAsync(db, id, c) ?? throw RunNotFound();
            await change(run, timeProvider.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(c);
            return true;
        }, ct);
    }

    private sealed class Row
    {
        public required AiWorkflow Run { get; init; }
        public required string Title { get; init; }
        public required Guid OrganizerId { get; init; }
    }

    private IQueryable<Row> Visible(bool all)
    {
        var userId = UserId;
        return from run in db.AiWorkflows.AsNoTracking()
               join ev in db.Events.AsNoTracking() on run.EventId equals ev.Id
               where all || ev.OrganizerId == userId
               select new Row { Run = run, Title = ev.Title, OrganizerId = ev.OrganizerId };
    }

    private async Task<IReadOnlyList<AiWorkflowStepResponse>> StepsAsync(Guid runId, CancellationToken ct)
    {
        var steps = await db.AiWorkflowSteps.AsNoTracking().Where(s => s.WorkflowId == runId).ToListAsync(ct);
        return
        [
            .. steps.OrderBy(s => AiSteps.Order(s.StepKey)).ThenBy(s => s.StepKey, StringComparer.Ordinal).Select(s =>
                new AiWorkflowStepResponse(s.Id, s.WorkflowId, s.StepKey, s.Agent, s.Status, s.StartedAt, s.FinishedAt,
                    JsonSerializer.Deserialize<JsonElement>(s.Summary), s.Error)),
        ];
    }

    private async Task<List<ProposalV1>> ProposalsAsync(Guid runId, CancellationToken ct)
    {
        var rows = await db.AiProposals.AsNoTracking().Where(p => p.WorkflowId == runId)
            .OrderByDescending(p => p.Version).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var results = (await db.AiValidationResults.AsNoTracking().Where(v => ids.Contains(v.ProposalId)).OrderBy(v => v.Id).ToListAsync(ct))
            .ToLookup(v => v.ProposalId);
        return [.. rows.Select(r => StoredProposal.ToContract(r, [.. results[r.Id].Select(ProposalReviews.ToResult)]))];
    }

    private static AiRunSummary Summary(AiWorkflow r, string title, Guid? proposalId, bool isVenue = false) =>
        new(r.Id, r.EventId, title, r.Status, r.ProgressStep, r.ProgressPercent, r.AttemptCount, r.Error, r.Model, r.CorrelationId,
            r.CreatedAt, r.StartedAt, r.FinishedAt, proposalId, r.TokensUsed, IsSample: r.CorrelationId is null,
            DurationMs: r is { StartedAt: { } started, FinishedAt: { } finished } ? (long)(finished - started).TotalMilliseconds : null,
            Kind: VenueRuns.KindOf(isVenue));

    private static ProblemException RunNotFound() => ProblemException.NotFound("The AI run does not exist.");
}

/// <summary>The planned graph nodes, in order (the AI service reports these).</summary>
public static class AiSteps
{
    public static IReadOnlyList<string> Planned { get; } =
        ["collect_context", "plan", "check_venue", "check_resources", "check_budget", "assemble_proposal"];

    public static int Order(string key)
    {
        for (var i = 0; i < Planned.Count; i++)
        {
            if (Planned[i] == key)
            {
                return i;
            }
        }

        return Planned.Count;
    }
}

internal static class AiRunRows
{
    /// <summary>The run row, locked until the transaction ends (take the event lock first).</summary>
    public static async Task<AiWorkflow?> LockAsync(EventFlowDbContext db, Guid id, CancellationToken ct) =>
        (await db.AiWorkflows.FromSql($"SELECT w.*, w.xmin FROM ai_workflows w WHERE w.id = {id} FOR UPDATE").ToListAsync(ct))
        .SingleOrDefault();
}
