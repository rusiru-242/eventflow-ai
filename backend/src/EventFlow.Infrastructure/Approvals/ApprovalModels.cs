using System.Text.Json;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>Approval settings, from <c>Approvals:*</c>.</summary>
public sealed class ApprovalOptions
{
    public const string SectionName = "Approvals";

    /// <summary>
    /// On submission, venue and equipment holds are extended to now + this (default 7 days), so they do not expire while
    /// the request is reviewed. Each hold is capped by its own maximum (Venues:/Resources:MaxHoldDuration after it was
    /// created) and is never shortened.
    /// </summary>
    public TimeSpan ReviewHoldDuration { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A pending request older than this gets an <c>approval.reminder</c>, then one per period (default 24 hours).</summary>
    public TimeSpan ReminderAfter { get; set; } = TimeSpan.FromHours(24);

    public static string? Validate(ApprovalOptions o) =>
        o.ReviewHoldDuration < TimeSpan.FromMinutes(1) ? "Approvals:ReviewHoldDuration must be at least 1 minute."
        : o.ReminderAfter < TimeSpan.FromMinutes(1) ? "Approvals:ReminderAfter must be at least 1 minute."
        : null;
}

public static class ApprovalAuditActions
{
    public const string Requested = "approval.requested";
    public const string Decided = "approval.decided";
    public const string Overridden = "approval.overridden";
    public const string PolicyCreated = "approval_policy.created";
    public const string PolicyChanged = "approval_policy.changed";
    public const string EventScheduled = "event.scheduled";

    public const string RequestEntity = "ApprovalRequest";
    public const string PolicyEntity = "ApprovalPolicy";
}

public sealed record ApprovalPolicyCommand(
    string Name, ApprovalAppliesTo AppliesTo, JsonElement Condition, string RequiredRole, int MinApprovals, int SortOrder, bool IsActive);

public sealed record ApprovalPolicyResponse(
    Guid Id, string Name, ApprovalAppliesTo AppliesTo, JsonElement Condition, Guid RequiredRoleId, string RequiredRole, int MinApprovals,
    int SortOrder, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt, string Version);

public sealed record ApprovalListQuery(ApprovalRequestStatus? Status, bool Mine);

/// <summary>
/// An approval request in the inbox. <see cref="Approvals"/> counts the Approve decisions so far;
/// <see cref="BudgetPlanned"/> is the sum of the budget's active lines.
/// </summary>
public sealed record ApprovalSummary(
    Guid Id, Guid EventId, string EventTitle, EventStatus EventStatus, Guid OrganizerId, string? OrganizerName, DateTime? EventStartsAt,
    DateTime? EventEndsAt, ApprovalRequestStatus Status, Guid? PolicyId, string? PolicyName, Guid RequiredRoleId, string RequiredRole,
    int MinApprovals, int Approvals, Guid RequestedBy, DateTime RequestedAt, DateTime? ClosedAt, string? BudgetPlanned, string? Currency);

public sealed record ApprovalDecisionResponse(
    Guid Id, Guid ApproverId, string? ApproverName, Guid RoleId, string RoleName, ApprovalDecisionType Decision, string? Comment,
    bool IsOverride, DateTime DecidedAt);

public sealed record ApprovalEventSummary(
    Guid Id, string Title, EventStatus Status, Guid OrganizerId, string? OrganizerName, string CategoryName, string CategorySlug,
    DateTime? StartsAt, DateTime? EndsAt, string TimeZone, int ExpectedAttendance);

public sealed record ApprovalBudgetSummary(
    Guid Id, string Currency, string TotalLimit, string Planned, BudgetStatus Status, IReadOnlyList<BudgetItemResponse> Items,
    BudgetEvaluationResponse Evaluation);

/// <summary>Everything a reviewer needs: the request, its decisions, the event, the budget with the rules run now, and the resources.</summary>
public sealed record ApprovalDetail(
    ApprovalSummary Request, IReadOnlyList<ApprovalDecisionResponse> Decisions, ApprovalEventSummary Event, ApprovalBudgetSummary? Budget,
    ReservationResponse? Reservation, IReadOnlyList<AllocationResponse> Allocations);

/// <summary>The new request, the Warning rule failures recorded with it, and the hold expiries after the extension.</summary>
public sealed record SubmissionResponse(
    ApprovalSummary Request, IReadOnlyList<RuleResultResponse> Warnings, IReadOnlyList<HoldExtension> HoldsExtended);

/// <summary>A hold moved later on submission (<see cref="Kind"/> is <c>reservation</c> or <c>allocation</c>).</summary>
public sealed record HoldExtension(string Kind, Guid Id, DateTime? From, DateTime To);

public sealed record DecisionCommand(ApprovalDecisionType Decision, string? Comment, bool Override);

public sealed record DecisionResult(ApprovalSummary Request, ApprovalDecisionResponse Decision);

/// <summary>Something that still blocks scheduling: an unconfirmed reservation or allocation.</summary>
public sealed record PendingConfirmation(string Kind, Guid Id, BookingStatus Status, DateTime? HoldExpiresAt, string Message);

public sealed record ScheduleResponse(
    Guid EventId, EventStatus Status, Guid BudgetId, BudgetStatus BudgetStatus, DateTime LockedAt, Guid ReservationId,
    IReadOnlyList<Guid> AllocationIds);

/// <summary>One approval request of an event as its organizer sees it (GET /events/{id}/approvals).</summary>
public sealed record EventApprovalResponse(ApprovalSummary Request, IReadOnlyList<ApprovalDecisionResponse> Decisions);
