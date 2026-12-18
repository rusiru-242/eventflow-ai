using System.Text.Json;
using System.Text.Json.Serialization;
using EventFlow.Domain.Ai;

namespace EventFlow.Infrastructure.Ai;

/// <summary>The JSON stored in <c>ai_proposals.payload</c>: what the agents proposed, without the server's own fields.</summary>
internal sealed record StoredProposal(
    RequirementsSummary Requirements, IReadOnlyList<VenueOption> VenueOptions, IReadOnlyList<ResourcePlanLine> ResourcePlan,
    ProposalCostEstimate CostEstimate, IReadOnlyList<ProposalRisk> Risks, IReadOnlyList<RequiredApproval> RequiredApprovals,
    IReadOnlyList<ComplianceFlag> ComplianceFlags, PlanningSection? Plan = null, VenueShortlistSection? VenueShortlist = null,
    ResourceProposalSection? ResourceProposal = null, BudgetAdviceSection? BudgetAdvice = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static ProposalV1 ToContract(AiProposal row, IReadOnlyList<ProposalValidationResult>? validation = null)
    {
        var p = JsonSerializer.Deserialize<StoredProposal>(row.Payload, Json)
                ?? throw new InvalidOperationException($"Proposal {row.Id} has no payload.");
        return new ProposalV1(row.Id, row.EventId, row.WorkflowId, row.Version, row.SchemaVersion, row.Status, p.Requirements,
            p.VenueOptions, p.ResourcePlan, p.CostEstimate, p.Risks, p.RequiredApprovals, p.ComplianceFlags, row.CreatedAt, p.Plan, validation,
            p.VenueShortlist, p.ResourceProposal, p.BudgetAdvice);
    }
}
