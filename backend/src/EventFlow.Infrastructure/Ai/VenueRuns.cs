using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// What a venue run was started with, stored in its <c>venue_search</c> step (<c>ai_workflow_steps.summary</c>): the
/// service's input and the backend's own entries (with the deterministic breakdown). It is the run's closed candidate
/// set: a proposal may only mention these venues.
/// </summary>
internal sealed record VenueRunSnapshot(string Kind, AiVenueRunInput Input, IReadOnlyList<VenueShortlistEntry> Entries);

internal static class VenueRuns
{
    public static string Serialize(AiVenueRunInput input, IReadOnlyList<VenueShortlistEntry> entries) =>
        JsonSerializer.Serialize(new VenueRunSnapshot(AiRunKinds.VenueSearch, input, entries), StoredProposal.Json);

    public static async Task<VenueRunSnapshot?> SnapshotAsync(EventFlowDbContext db, Guid runId, CancellationToken ct)
    {
        var summary = await db.AiWorkflowSteps.AsNoTracking()
            .Where(s => s.WorkflowId == runId && s.Agent == AiRunKinds.VenueStepAgent && s.StepKey == AiRunKinds.VenueStepKey)
            .Select(s => s.Summary).FirstOrDefaultAsync(ct);
        return summary is null ? null : JsonSerializer.Deserialize<VenueRunSnapshot>(summary, StoredProposal.Json);
    }

    /// <summary>Of these runs, the venue runs.</summary>
    public static async Task<HashSet<Guid>> VenueRunIdsAsync(EventFlowDbContext db, IReadOnlyCollection<Guid> runIds, CancellationToken ct) =>
        runIds.Count == 0
            ? []
            : [.. await db.AiWorkflowSteps.AsNoTracking()
                .Where(s => runIds.Contains(s.WorkflowId) && s.Agent == AiRunKinds.VenueStepAgent && s.StepKey == AiRunKinds.VenueStepKey)
                .Select(s => s.WorkflowId).ToListAsync(ct)];

    public static IQueryable<Guid> VenueRunIds(EventFlowDbContext db) =>
        db.AiWorkflowSteps.Where(s => s.Agent == AiRunKinds.VenueStepAgent && s.StepKey == AiRunKinds.VenueStepKey)
            .Select(s => s.WorkflowId);

    public static string KindOf(bool isVenue) => isVenue ? AiRunKinds.VenueSearch : AiRunKinds.Planning;
}
