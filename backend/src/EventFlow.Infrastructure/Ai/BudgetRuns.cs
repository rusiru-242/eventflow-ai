using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>What a budget run was started with, stored in its <c>budget_check</c> step: the closed rule and fix sets and the fingerprint.</summary>
internal sealed record BudgetRunSnapshot(string Kind, BudgetRunFacts Facts);

internal static class BudgetRuns
{
    public const string StepKey = "budget_check";
    public const string StepAgent = "budget";

    public static string Serialize(BudgetRunFacts facts) =>
        JsonSerializer.Serialize(new BudgetRunSnapshot(AiWorkflowKinds.BudgetCheck, facts), StoredProposal.Json);

    public static async Task<BudgetRunSnapshot?> SnapshotAsync(EventFlowDbContext db, Guid runId, CancellationToken ct)
    {
        var summary = await db.AiWorkflowSteps.AsNoTracking()
            .Where(s => s.WorkflowId == runId && s.Agent == StepAgent && s.StepKey == StepKey)
            .Select(s => s.Summary).FirstOrDefaultAsync(ct);
        return summary is null ? null : JsonSerializer.Deserialize<BudgetRunSnapshot>(summary, StoredProposal.Json);
    }
}
