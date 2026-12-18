using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Ai;

/// <summary>One AI run that took part in the event, as an approver sees it.</summary>
public sealed record AssistanceRun(string Kind, string Title, string Status, Guid RunId, DateTime CreatedAt, DateTime? FinishedAt, bool Ai);

/// <summary>A human action that used AI output: who did what and when (read from the audit trail).</summary>
public sealed record AssistanceAction(string Action, string Description, Guid? ActorId, DateTime At);

public sealed record AssistanceExplanation(string RuleCode, string Text);

/// <summary>What an approver sees about AI involvement. The rule results in the approval detail remain the only compliance verdict.</summary>
public sealed record ApprovalAssistance(
    Guid ApprovalId, Guid EventId, bool Used, IReadOnlyList<AssistanceRun> Runs, IReadOnlyList<AssistanceAction> HumanActions,
    IReadOnlyList<AssistanceExplanation> RuleExplanations, string Statement);

/// <summary>
/// The approver's "AI assistance" panel: which agents ran for the event, which of their results people accepted or applied,
/// and the AI's rule explanations next to (never instead of) the deterministic rule results. Visibility follows the approval
/// detail, so a request the caller may not see answers 404.
/// </summary>
public sealed class ApprovalAssistanceService(EventFlowDbContext db, ApprovalService approvals)
{
    private static readonly string[] Tracked =
    [
        AiAuditActions.ProposalAccepted, AiAuditActions.ProposalRejected, AiAuditActions.BudgetFixApplied,
        AiAuditActions.ResourceAllocationRequested, AiAuditActions.WorkflowStageStarted,
    ];

    public async Task<ApprovalAssistance> GetAsync(Guid approvalId, CancellationToken ct)
    {
        var detail = await approvals.GetAsync(approvalId, ct);
        var eventId = detail.Event.Id;

        var workflows = await db.AiWorkflows.AsNoTracking().Where(w => w.EventId == eventId).OrderBy(w => w.CreatedAt).ThenBy(w => w.Id).ToListAsync(ct);
        var proposals = await db.AiProposals.AsNoTracking().Where(p => p.EventId == eventId).Select(p => new { p.Id, p.WorkflowId, p.Status }).ToListAsync(ct);
        var runs = workflows.Select(w => new AssistanceRun(w.Kind, KindTitle(w.Kind), w.Status.ToString(), w.Id, w.CreatedAt, w.FinishedAt,
            proposals.Any(p => p.WorkflowId == w.Id && p.Status != AiProposalStatus.Invalid) && w.Status is not (AiWorkflowStatus.Failed or AiWorkflowStatus.TimedOut or AiWorkflowStatus.Cancelled)))
            .ToList();

        var ids = new HashSet<string>(proposals.Select(p => p.Id.ToString())) { eventId.ToString() };
        var rows = await db.AuditLogs.AsNoTracking().Where(a => Tracked.Contains(a.Action) && ids.Contains(a.EntityId))
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).Select(a => new { a.Action, a.ActorId, a.OccurredAt, a.Changes }).ToListAsync(ct);
        var actions = rows.Select(a => new AssistanceAction(a.Action, Describe(a.Action, a.Changes), a.ActorId, a.OccurredAt)).ToList();

        var explanations = new List<AssistanceExplanation>();
        var budgetRun = workflows.LastOrDefault(w => w.Kind == AiWorkflowKinds.BudgetCheck);
        if (budgetRun is not null && proposals.FirstOrDefault(p => p.WorkflowId == budgetRun.Id && p.Status == AiProposalStatus.Validated) is { } valid &&
            await db.AiProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == valid.Id, ct) is { } row &&
            StoredProposal.ToContract(row).BudgetAdvice is { } advice)
        {
            explanations.AddRange(advice.Explanations.Select(e => new AssistanceExplanation(e.RuleCode, e.Text)));
        }

        return new ApprovalAssistance(approvalId, eventId, runs.Any(r => r.Ai) || actions.Count > 0, runs, actions, explanations,
            "AI only proposes. The rule results in this request are computed by the backend and are the only compliance verdict; AI text explains them and cannot change them.");
    }

    private static string KindTitle(string kind) => kind switch
    {
        AiWorkflowKinds.Planning => "Plan",
        AiWorkflowKinds.VenueSearch => "Venue shortlist",
        AiWorkflowKinds.ResourceSearch => "Equipment list",
        AiWorkflowKinds.BudgetCheck => "Budget check",
        _ => kind,
    };

    private static string Describe(string action, string changes)
    {
        var detail = "";
        if (action == AiAuditActions.BudgetFixApplied)
        {
            try
            {
                using var doc = JsonDocument.Parse(changes);
                string? Read(string name) => doc.RootElement.EnumerateObject()
                    .FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
                var by = Read("recommendedBy");
                var kind = Read("kind");
                detail = $"{(kind is null ? "" : kind.Replace('_', ' '))}{(by is null ? "" : $" (ordered by {by.Replace('_', ' ')})")}".Trim();
            }
            catch (JsonException)
            {
                // an unreadable change set only loses the detail
            }
        }

        return action switch
        {
            AiAuditActions.ProposalAccepted => "The organizer accepted an AI proposal.",
            AiAuditActions.ProposalRejected => "The organizer rejected an AI proposal.",
            AiAuditActions.BudgetFixApplied => "The organizer applied a budget fix" + (detail.Length > 0 ? $": {detail}." : "."),
            AiAuditActions.ResourceAllocationRequested => "The organizer requested equipment holds from the AI list.",
            AiAuditActions.WorkflowStageStarted => "The organizer asked for an AI stage.",
            _ => action,
        };
    }
}
