using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// What a resource run was started with, stored in its <c>resource_search</c> step (<c>ai_workflow_steps.summary</c>): the
/// service's input (the need lines and their candidate catalog), the normalised needs and the filters. It is the run's closed
/// candidate set: a proposal may only choose these items for these needs.
/// </summary>
internal sealed record ResourceRunSnapshot(string Kind, ResourceRunFacts Facts);

internal static class ResourceRuns
{
    public const string StepKey = "resource_search";
    public const string StepAgent = "resource";

    public static string Serialize(ResourceRunFacts facts) =>
        JsonSerializer.Serialize(new ResourceRunSnapshot(AiRunKinds.ResourceSearch, facts), StoredProposal.Json);

    public static async Task<ResourceRunSnapshot?> SnapshotAsync(EventFlowDbContext db, Guid runId, CancellationToken ct)
    {
        var summary = await db.AiWorkflowSteps.AsNoTracking()
            .Where(s => s.WorkflowId == runId && s.Agent == StepAgent && s.StepKey == StepKey)
            .Select(s => s.Summary).FirstOrDefaultAsync(ct);
        return summary is null ? null : JsonSerializer.Deserialize<ResourceRunSnapshot>(summary, StoredProposal.Json);
    }
}
