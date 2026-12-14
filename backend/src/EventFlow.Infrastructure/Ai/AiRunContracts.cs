using System.Text.Json;
using EventFlow.Domain.Ai;

namespace EventFlow.Infrastructure.Ai;

// Runs as people see them, and what the AI service sends back. ProposalV1 and its parts are in AiContract.cs.

public sealed record AiRunSummary(
    Guid Id, Guid EventId, string EventTitle, AiWorkflowStatus Status, string? ProgressStep, int ProgressPercent, int AttemptCount,
    string? Error, string? Model, string? CorrelationId, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt, Guid? ProposalId);

/// <summary>A run with its steps and proposals. <c>canCancel</c> and <c>canRetry</c> are about this caller.</summary>
public sealed record AiRunDetail(
    AiRunSummary Run, IReadOnlyList<AiWorkflowStepResponse> Steps, IReadOnlyList<ProposalV1> Proposals, bool CanCancel, bool CanRetry);

/// <summary>POST /ai/runs/{id}/progress from the AI service. <c>failRun</c> ends the run with <c>error</c>.</summary>
public sealed record AiProgressInput(
    Guid DispatchId, string Step, int Percent, AiStepStatus State, string? Error = null, bool FailRun = false, string? Model = null,
    int? TokensUsed = null);

public sealed record AiProgressResponse(Guid RunId, AiWorkflowStatus Status);

/// <summary>POST /ai/proposals from the AI service: the parts of ProposalV1 the agents produce.</summary>
public sealed record ProposalSubmissionInput(
    Guid RunId, Guid DispatchId, string SchemaVersion, RequirementsSummary Requirements, IReadOnlyList<VenueOption> VenueOptions,
    IReadOnlyList<ResourcePlanLine> ResourcePlan, ProposalCostEstimate CostEstimate, IReadOnlyList<ProposalRisk> Risks,
    IReadOnlyList<RequiredApproval> RequiredApprovals, IReadOnlyList<ComplianceFlag> ComplianceFlags);

public sealed record ProposalSubmissionResponse(Guid ProposalId, int Version, Guid RunId, AiWorkflowStatus RunStatus);

// ---- Context for the AI service: what planning needs, and no names, e-mail addresses or attendees --------------

public sealed record AiEventContext(
    Guid EventId, string Title, string? Description, string? Category, string TimeZone, DateTime? StartsAt, DateTime? EndsAt,
    string Objectives, PlanningRequirements Requirements, string PlatformCurrency);

public sealed record AiVenueContext(
    Guid VenueId, string Name, string City, int Capacity, IReadOnlyList<string> Features, string PriceEstimate, string Currency);

public sealed record AiEquipmentContext(
    Guid EquipmentId, string Name, string Category, int Capacity, int Available, string DailyRate, string Currency);

public sealed record AiBudgetRuleContext(string Code, string Name, string RuleType, string Severity, JsonElement Parameters);

/// <summary>The body sent to the AI service's POST /v1/runs.</summary>
public sealed record AiRunRequest(Guid RunId, Guid DispatchId, Guid EventId, string CorrelationId);
