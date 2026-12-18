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

    /// <summary>The kind of each of these runs (<c>ai_workflows.kind</c>).</summary>
    public static async Task<Dictionary<Guid, string>> KindsAsync(EventFlowDbContext db, IReadOnlyCollection<Guid> runIds, CancellationToken ct) =>
        runIds.Count == 0
            ? []
            : await db.AiWorkflows.AsNoTracking().Where(w => runIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Kind, ct);
}
