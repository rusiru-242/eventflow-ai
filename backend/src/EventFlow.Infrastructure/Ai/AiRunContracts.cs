using System.Text.Json;
using EventFlow.Domain.Ai;

namespace EventFlow.Infrastructure.Ai;

// Runs as people see them, and what the AI service sends back. ProposalV1 and its parts are in AiContract.cs.

public sealed record AiRunSummary(
    Guid Id, Guid EventId, string EventTitle, AiWorkflowStatus Status, string? ProgressStep, int ProgressPercent, int AttemptCount,
    string? Error, string? Model, string? CorrelationId, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt, Guid? ProposalId,
    int TokensUsed = 0, bool IsSample = false, long? DurationMs = null, string Kind = AiRunKinds.Planning);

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
    IReadOnlyList<RequiredApproval> RequiredApprovals, IReadOnlyList<ComplianceFlag> ComplianceFlags, PlanningSection? Plan = null,
    VenueShortlistInput? VenueShortlist = null, ResourceProposalInput? ResourceProposal = null, BudgetAdviceInput? BudgetAdvice = null);

/// <summary><c>status</c> is <c>Validated</c>, or <c>Invalid</c> when a blocking rule failed (the proposal is kept, never applied).</summary>
public sealed record ProposalSubmissionResponse(Guid ProposalId, int Version, Guid RunId, AiWorkflowStatus RunStatus,
    AiProposalStatus Status = AiProposalStatus.Validated);

/// <summary>The outcome of accepting a proposal: what was applied to the event, and what stays proposal-only and why.</summary>
public sealed record ProposalReviewResult(ProposalV1 Proposal, IReadOnlyList<string> Applied, IReadOnlyList<ProposalOnlySection> ProposalOnly);

public sealed record ProposalOnlySection(string Section, string Reason);

/// <summary>The body of POST /proposals/{id}/reject.</summary>
public sealed record RejectProposalInput(string Reason);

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
/// <remarks>
/// <c>venue</c> is present for a venue run only: the backend's candidate list, which the service can score but not extend.
/// <c>resource</c> is present for a resource run only: the need lines and their candidate catalog, which the service can choose
/// from but not extend.
/// </remarks>
public sealed record AiRunRequest(
    Guid RunId, Guid DispatchId, Guid EventId, string CorrelationId, AiVenueRunInput? Venue = null, AiResourceRunInput? Resource = null,
    AiBudgetRunInput? Budget = null);
