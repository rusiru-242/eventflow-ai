using System.Text.Json;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Jobs;

namespace EventFlow.Infrastructure.Admin;

// ---- Overview and system health ------------------------------------------------------------------------------

public sealed record RoleUserCount(string Role, int Count);

public sealed record EventStatusCount(EventStatus Status, int Count);

/// <summary>Holds that expire within 48 hours; null for a kind the caller may not see.</summary>
public sealed record ExpiringHolds(int? Venue, int? Equipment);

public sealed record OutboxCounts(int Pending, int DeadLetter);

/// <summary>Each section is null unless the caller holds the permission for it.</summary>
public sealed record AdminOverviewResponse(
    IReadOnlyList<RoleUserCount>? UsersByRole, IReadOnlyList<EventStatusCount>? EventsByStatus, int? PendingApprovals,
    ExpiringHolds? HoldsExpiring, int? ActiveShortages, OutboxCounts? Outbox, IReadOnlyList<AuditLogItem>? RecentActivity,
    DateTime GeneratedAt);

public sealed record JobHealth(
    string Name, bool Enabled, double IntervalSeconds, DateTime? LastStartedAt, DateTime? LastFinishedAt, JobOutcome? LastOutcome,
    int? ItemsProcessed);

/// <summary>E-mail delivery state: <c>Disabled</c> until a sender is configured, else <c>Configured</c>; counters are since this instance started.</summary>
public sealed record EmailDeliveryInfo(string Status, long Sent, long Failed, long Dropped);

/// <summary><see cref="Note"/> says that job runs are those of the answering instance only.</summary>
public sealed record SystemHealthResponse(
    string Version, bool DatabaseHealthy, OutboxCounts Outbox, IReadOnlyList<JobHealth> Jobs, EmailDeliveryInfo Email, string Note,
    DateTime CheckedAt);

// ---- Audit logs ------------------------------------------------------------------------------------------------

public sealed record AuditLogQuery(
    Guid? ActorId, ActorType? ActorType, string? Action, string? EntityType, string? EntityId, DateTime? From, DateTime? To);

public sealed record AuditLogItem(
    Guid Id, DateTime OccurredAt, Guid? ActorId, string? ActorName, ActorType ActorType, string Action, string EntityType,
    string EntityId);

public sealed record AuditLogDetail(
    Guid Id, DateTime OccurredAt, Guid? ActorId, string? ActorName, ActorType ActorType, string Action, string EntityType,
    string EntityId, JsonElement Changes, string? IpAddress, string? CorrelationId);

/// <summary>Configuration section <c>Audit</c>.</summary>
public sealed class AuditOptions
{
    public const string SectionName = "Audit";

    /// <summary>The longest date range one export may cover.</summary>
    public int MaxExportDays { get; set; } = 31;

    public static string? Validate(AuditOptions o) => o.MaxExportDays is < 1 or > 3660 ? "Audit:MaxExportDays must be between 1 and 3660." : null;
}

// ---- Budgets ---------------------------------------------------------------------------------------------------

public sealed record BudgetListQuery(BudgetStatus? Status, bool? OverLimit, bool? HasBlockingFailures, string? Search);

/// <summary>One budget with the active rules run now against its active lines.</summary>
public sealed record BudgetListItem(
    Guid BudgetId, Guid EventId, string EventTitle, EventStatus EventStatus, BudgetStatus Status, string TotalLimit, string Planned,
    string Currency, bool OverLimit, bool HasBlockingFailures, int WarningCount, DateTime UpdatedAt);

// ---- Settings ----------------------------------------------------------------------------------------------------

/// <summary><see cref="Type"/> is <c>string</c>, <c>email</c>, <c>integer</c> or <c>boolean</c>.</summary>
public sealed record SettingResponse(
    string Key, string Type, JsonElement Value, string Label, string Description, bool ReadOnly, int? Min, int? Max,
    DateTime? UpdatedAt);

public sealed record SettingChange(string Key, JsonElement Value);

// ---- Contact messages ------------------------------------------------------------------------------------------

public sealed record ContactMessageResponse(
    Guid Id, string Name, string Email, string Subject, string Message, DateTime CreatedAt, DateTime? HandledAt, Guid? HandledBy,
    string? HandledByName);
