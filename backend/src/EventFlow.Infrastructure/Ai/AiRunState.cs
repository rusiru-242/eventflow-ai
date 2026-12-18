using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>The AI side of a check, for the UI, from the latest run of a kind: none, not_enabled, queued, running, ready, rejected or failed.</summary>
internal static class AiRunStates
{
    public static async Task<AiAssistState> ForAsync(EventFlowDbContext db, bool enabled, AiWorkflow? run, CancellationToken ct)
    {
        if (run is null)
        {
            return new AiAssistState(enabled ? "none" : "not_enabled", null, null, null);
        }

        switch (run.Status)
        {
            case AiWorkflowStatus.Queued:
                return new AiAssistState("queued", run.Id, null, null);
            case AiWorkflowStatus.Running:
                return new AiAssistState("running", run.Id, null, null);
            case AiWorkflowStatus.Failed or AiWorkflowStatus.TimedOut:
                return new AiAssistState("failed", run.Id, null, run.Error ?? "The AI run failed.");
            case AiWorkflowStatus.Cancelled:
                return new AiAssistState("failed", run.Id, null, "The AI run was cancelled.");
        }

        var proposal = await db.AiProposals.AsNoTracking().Where(p => p.WorkflowId == run.Id).OrderByDescending(p => p.Version)
            .Select(p => new { p.Id, p.Status }).FirstOrDefaultAsync(ct);
        if (proposal is null)
        {
            return new AiAssistState("running", run.Id, null, null);
        }

        switch (proposal.Status)
        {
            case AiProposalStatus.Validated:
                return new AiAssistState("ready", run.Id, proposal.Id, null);
            case AiProposalStatus.Invalid:
            {
                var failed = await db.AiValidationResults.AsNoTracking()
                    .Where(v => v.ProposalId == proposal.Id && !v.Passed && v.Severity == ValidationSeverity.Blocking)
                    .OrderBy(v => v.Id).Select(v => v.Message).ToListAsync(ct);
                return new AiAssistState("rejected", run.Id, proposal.Id, string.Join(" ", failed.Take(3)));
            }

            default:
                return new AiAssistState("none", run.Id, proposal.Id, null);
        }
    }
}
