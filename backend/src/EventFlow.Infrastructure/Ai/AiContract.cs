using System.Text.Json;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Events;

namespace EventFlow.Infrastructure.Ai;

// AI API contract v1 (docs/adr/0004-ai-api-contract-v1.md). These shapes are frozen: a change needs a new ADR and a new
// schema version. Until Phases 13–17 only planning requests are stored; every other AI endpoint answers 501
// ai-not-enabled.

/// <summary>How the event takes place.</summary>
public enum EventFormat
{
    InPerson,
    Hybrid,
    Online,
}

/// <summary>A UTC window (<see cref="From"/> before <see cref="To"/>).</summary>
public sealed record TimeWindowDto(DateTime From, DateTime To);

/// <summary>Equipment the organizer would like: a category or item name as they wrote it, and how many.</summary>
public sealed record EquipmentWish(string CategoryOrItem, int Quantity);

/// <summary>
/// What the planning agents work from. <see cref="BudgetLimit"/> is a 2-decimal string in <see cref="Currency"/>
/// (the platform currency); both are null when there is no limit.
/// </summary>
public sealed record PlanningRequirements(
    int ExpectedAttendance, TimeWindowDto? PreferredWindow, decimal? DurationHours, EventFormat Format,
    IReadOnlyList<string> RequiredVenueFeatures, IReadOnlyList<EquipmentWish> EquipmentWishes, string? BudgetLimit, string? Currency,
    string? Notes);

/// <summary>One saved version of an event's planning request (table <c>event_requests</c>; rows are never updated).</summary>
public sealed record EventRequestResponse(
    Guid Id, Guid EventId, int Version, string Objectives, PlanningRequirements Requirements, Guid SubmittedBy, DateTime SubmittedAt);

/// <summary>
/// The answer to POST /events/{id}/planning-requests. <see cref="AiStatus"/> is <c>not-enabled</c> until Phase 13
/// (no workflow is started; <see cref="WorkflowId"/> is null). From Phase 13 it is <c>queued</c> with a workflow id.
/// </summary>
public sealed record PlanningRequestResult(EventRequestResponse EventRequest, string AiStatus, Guid? WorkflowId);

public static class AiStatuses
{
    public const string NotEnabled = "not-enabled";
    public const string Queued = "queued";
}

// ---- Workflows ----------------------------------------------------------------------------------------------

public sealed record AiWorkflowResponse(
    Guid Id, Guid EventId, Guid EventRequestId, AiWorkflowStatus Status, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt,
    string? Error, Guid? ProposalId);

/// <summary>One agent step. <see cref="Summary"/> is the agent's structured summary (no prompts, no tool arguments).</summary>
public sealed record AiWorkflowStepResponse(
    Guid Id, Guid WorkflowId, string StepKey, string Agent, AiStepStatus Status, DateTime? StartedAt, DateTime? FinishedAt,
    JsonElement Summary, string? Error);

// ---- Proposal v1 --------------------------------------------------------------------------------------------

/// <summary>The requirements as the agents understood them, with a one-paragraph summary.</summary>
public sealed record RequirementsSummary(
    int ExpectedAttendance, TimeWindowDto? PreferredWindow, decimal? DurationHours, EventFormat Format,
    IReadOnlyList<string> RequiredVenueFeatures, string? BudgetLimit, string? Currency, string Summary);

/// <summary>A ranked venue (1 = best) with why it fits, what conflicts, and the price for the window.</summary>
public sealed record VenueOption(
    Guid VenueId, int Rank, TimeWindowDto Window, IReadOnlyList<string> FitReasons, IReadOnlyList<string> Conflicts,
    string? PriceEstimate, string Currency);

/// <summary>Equipment to allocate for a window, alternatives if it runs short, and the quantity missing (0 = enough).</summary>
public sealed record ResourcePlanLine(
    Guid EquipmentId, int Quantity, TimeWindowDto Window, IReadOnlyList<Guid> Alternatives, int Shortage);

public sealed record ProposalCostLine(BudgetCategory Category, string Description, string Amount);

/// <summary>Cost lines by category and their total, 2-decimal strings in <see cref="Currency"/>.</summary>
public sealed record ProposalCostEstimate(IReadOnlyList<ProposalCostLine> Lines, string Total, string Currency);

public sealed record ProposalRisk(string Code, ValidationSeverity Severity, string Message);

// ---- Planning section (Phase 14, additive and optional) ----------------------------------------------------------
// Written by the planning agent. Times are offsets from the event start; nothing here is a date the model chose.

public sealed record PlanAgendaItem(string Title, int StartOffsetMinutes, int DurationMinutes, string? Description);

public sealed record PlanTask(string Title, int DueDaysBeforeEvent, string Priority);

public sealed record PlanVenueCriteria(
    int MinCapacity, IReadOnlyList<string> RequiredFeatures, IReadOnlyList<string> PreferredFeatures, string? Notes);

public sealed record PlanEquipmentNeed(string Category, int Quantity, string? Notes);

public sealed record PlanBudgetLine(BudgetCategory Category, string Description, string Amount);

public sealed record PlanBudgetOutline(IReadOnlyList<PlanBudgetLine> Lines, string Total, string Currency);

/// <summary>Agenda, tasks, venue criteria, equipment needs, budget outline and assumptions of a planning proposal.</summary>
public sealed record PlanningSection(
    IReadOnlyList<PlanAgendaItem> Agenda, IReadOnlyList<PlanTask> Tasks, PlanVenueCriteria VenueCriteria,
    IReadOnlyList<PlanEquipmentNeed> EquipmentNeeds, PlanBudgetOutline BudgetOutline, IReadOnlyList<string> Assumptions);

/// <summary>An approval the proposal needs before it can run (routed like the manual path's policies).</summary>
public sealed record RequiredApproval(string Role, int MinApprovals, string Reason);

public sealed record ComplianceFlag(string Code, ValidationSeverity Severity, string Message);

/// <summary>
/// ProposalV1: what the agents propose for an event. It only proposes: nothing in it is booked until a human approves
/// it and POST /proposals/{id}/execute runs the same validated commands as the manual path (CLAUDE.md rule 6).
/// </summary>
public sealed record ProposalV1(
    Guid Id, Guid EventId, Guid WorkflowId, int Version, string SchemaVersion, AiProposalStatus Status,
    RequirementsSummary Requirements, IReadOnlyList<VenueOption> VenueOptions, IReadOnlyList<ResourcePlanLine> ResourcePlan,
    ProposalCostEstimate CostEstimate, IReadOnlyList<ProposalRisk> Risks, IReadOnlyList<RequiredApproval> RequiredApprovals,
    IReadOnlyList<ComplianceFlag> ComplianceFlags, DateTime CreatedAt, PlanningSection? Plan = null,
    IReadOnlyList<ProposalValidationResult>? Validation = null, VenueShortlistSection? VenueShortlist = null,
    ResourceProposalSection? ResourceProposal = null, BudgetAdviceSection? BudgetAdvice = null)
{
    public const string CurrentSchemaVersion = "1.0";
}

public sealed record ProposalValidationResult(string RuleCode, ValidationSeverity Severity, bool Passed, string Message);

/// <summary>The backend's checks of a proposal (availability, budget rules, policies). Valid = no Blocking failure.</summary>
public sealed record ProposalValidationResponse(
    Guid ProposalId, int ProposalVersion, bool Valid, IReadOnlyList<ProposalValidationResult> Results, DateTime ValidatedAt);

/// <summary>The body of POST /proposals/{id}/execute: the version the human approved (a newer one is refused).</summary>
public sealed record ExecuteProposalInput(int ProposalVersion);

public sealed record ProposalExecutionResponse(
    Guid ProposalId, AiProposalStatus Status, Guid EventId, EventStatus EventStatus, DateTime ExecutedAt);
