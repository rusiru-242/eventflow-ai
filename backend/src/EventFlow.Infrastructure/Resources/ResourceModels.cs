using EventFlow.Domain.Common;
using EventFlow.Domain.Inventory;

namespace EventFlow.Infrastructure.Resources;

/// <summary>Allocation holds (configuration section <c>Resources</c>).</summary>
public sealed class ResourceOptions
{
    public const string SectionName = "Resources";

    /// <summary>How long a new allocation hold lasts.</summary>
    public TimeSpan HoldDuration { get; set; } = TimeSpan.FromHours(72);

    /// <summary>How far after its creation a hold may be extended.</summary>
    public TimeSpan MaxHoldDuration { get; set; } = TimeSpan.FromDays(14);

    public static string? Validate(ResourceOptions o) =>
        o.HoldDuration < TimeSpan.FromMinutes(1) ? "Resources:HoldDuration must be at least 1 minute."
        : o.MaxHoldDuration < o.HoldDuration ? "Resources:MaxHoldDuration must not be shorter than Resources:HoldDuration."
        : null;
}

public static class ResourceAuditActions
{
    public const string StockAdjusted = "equipment.stock_adjusted";
    public const string EquipmentDeleted = "equipment.deleted";
    public const string UnitAdded = "equipment.unit_added";
    public const string UnitChanged = "equipment.unit_changed";
    public const string AllocationHeld = "allocation.held";
    public const string AllocationConfirmed = "allocation.confirmed";
    public const string AllocationReleased = "allocation.released";
    public const string AllocationExpired = "allocation.expired";
    public const string HoldExtended = "allocation.hold_extended";
    public const string MovementRecorded = "allocation.movement_recorded";

    public const string EquipmentEntity = "Equipment";
    public const string UnitEntity = "EquipmentUnit";
    public const string AllocationEntity = "ResourceAllocation";
}

// ---- Catalogue ----------------------------------------------------------------------------------------------

public sealed record EquipmentCategoryResponse(Guid Id, string Name, int EquipmentCount);

public sealed record EquipmentCommand(
    Guid CategoryId, string Name, string? Sku, string? Description, string? UnitOfMeasure, decimal DailyRate, string? Currency,
    bool IsSerialized, bool IsActive, int? InitialQuantity);

public sealed record EquipmentListQuery(Guid? CategoryId, string? Search, bool? Active, bool? Serialized);

/// <summary>Units of a serialized item by status.</summary>
public sealed record UnitCounts(int Available, int InUse, int Maintenance, int Retired);

/// <summary>
/// An equipment item. <see cref="Capacity"/> is what can be allocated: <see cref="TotalQuantity"/> for non-serialized
/// items, the units that are Available or InUse for serialized ones.
/// </summary>
public sealed record EquipmentResponse(
    Guid Id, Guid CategoryId, string CategoryName, string Name, string Sku, string? Description, string UnitOfMeasure,
    int TotalQuantity, int Capacity, string DailyRate, string Currency, bool IsSerialized, bool IsActive, UnitCounts? Units,
    DateTime CreatedAt, DateTime UpdatedAt, string Version);

public sealed record EquipmentSummary(
    Guid Id, Guid CategoryId, string CategoryName, string Name, string Sku, string UnitOfMeasure, int TotalQuantity, int Capacity,
    string DailyRate, string Currency, bool IsSerialized, bool IsActive);

public sealed record EquipmentUnitResponse(
    Guid Id, Guid EquipmentId, string SerialNumber, EquipmentUnitStatus Status, DateTime CreatedAt, DateTime UpdatedAt, string Version);

/// <summary>A future segment where allocations need more than the item's capacity.</summary>
public sealed record ShortageWarning(DateTime From, DateTime To, int Capacity, int Demand, int Shortfall);

public sealed record StockAdjustmentResponse(EquipmentResponse Equipment, int Delta, IReadOnlyList<ShortageWarning> Warnings);

// ---- Availability -------------------------------------------------------------------------------------------

public sealed record DemandSegmentResponse(DateTime From, DateTime To, int Quantity);

/// <summary>An allocation using the item in the window. The ids and title are null for callers without allocations.read_any.</summary>
public sealed record EquipmentBusyInterval(
    DateTime From, DateTime To, int Quantity, BookingStatus Status, Guid? AllocationId = null, Guid? EventId = null, string? EventTitle = null);

public sealed record EquipmentAvailabilityResponse(
    Guid EquipmentId, DateTime From, DateTime To, int Capacity, int PeakDemand, int Available, int Requested, bool Fits, bool Detailed,
    IReadOnlyList<DemandSegmentResponse> Segments, IReadOnlyList<EquipmentBusyInterval> Allocations);

public sealed record ItemAvailability(Guid EquipmentId, string Name, int Requested, int Capacity, int PeakDemand, int Available, bool Fits);

public sealed record BatchAvailabilityResponse(DateTime From, DateTime To, bool Fits, IReadOnlyList<ItemAvailability> Items);

// ---- Allocations ----------------------------------------------------------------------------------------------

public sealed record AllocationItemCommand(Guid EquipmentId, int Quantity);

/// <summary><c>dailyRate × days × quantity</c>; days are the calendar days the window touches in the event's time zone.</summary>
public sealed record CostEstimate(string Amount, string Currency, string DailyRate, int Days, int Quantity);

public sealed record AllocationResponse(
    Guid Id, Guid EventId, Guid EquipmentId, string EquipmentName, string Sku, int Quantity, DateTime From, DateTime To,
    BookingStatus Status, DateTime? HoldExpiresAt, DateTime? ConfirmedAt, Guid? ConfirmedBy, CostEstimate Cost,
    DateTime CreatedAt, DateTime UpdatedAt);

/// <summary>The allocations made by one request (one per item) and their total estimated cost.</summary>
public sealed record AllocationSetResponse(IReadOnlyList<AllocationResponse> Allocations, string TotalCost, string Currency);

public sealed record AllocationCalendarItem(
    Guid Id, Guid EquipmentId, string EquipmentName, Guid EventId, string EventTitle, Guid OrganizerId, string? OrganizerName,
    int Quantity, DateTime From, DateTime To, BookingStatus Status, DateTime? HoldExpiresAt, DateTime? ConfirmedAt);

public sealed record AllocationListQuery(Guid? EquipmentId, DateTime? From, DateTime? To, BookingStatus? Status);

// ---- Movements and shortages --------------------------------------------------------------------------------

public sealed record MovementCommand(MovementType Type, int Quantity, Guid? EquipmentUnitId, string? Notes);

public sealed record MovementResponse(
    Guid Id, Guid AllocationId, MovementType Type, int Quantity, Guid? EquipmentUnitId, string? SerialNumber, DateTime OccurredAt,
    Guid PerformedBy, string? Notes);

public sealed record MovementSummary(int Allocated, int CheckedOut, int Returned, int Damaged, int Lost, int Outstanding);

public sealed record MovementListResponse(Guid AllocationId, MovementSummary Summary, IReadOnlyList<MovementResponse> Movements);

public sealed record RecordedMovementResponse(MovementResponse Movement, MovementSummary Summary);

public sealed record AffectedAllocation(
    Guid AllocationId, Guid EventId, string EventTitle, int Quantity, BookingStatus Status, DateTime From, DateTime To);

public sealed record ShortageSegmentResponse(
    DateTime From, DateTime To, int Capacity, int Demand, int Shortfall, IReadOnlyList<AffectedAllocation> Allocations);

public sealed record EquipmentShortage(Guid EquipmentId, string Name, string Sku, int Capacity, IReadOnlyList<ShortageSegmentResponse> Segments);

public sealed record ShortageReport(DateTime From, DateTime To, IReadOnlyList<EquipmentShortage> Items);
