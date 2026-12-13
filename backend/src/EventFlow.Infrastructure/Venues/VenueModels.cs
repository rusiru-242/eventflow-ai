using System.Text.Json.Serialization;
using EventFlow.Domain.Common;
using EventFlow.Domain.Venues;

namespace EventFlow.Infrastructure.Venues;

public sealed record VenueFeatureRef(Guid Id, string Code, string Name, string? Notes);

/// <summary>A venue in a list. Money is a 2-decimal string in <see cref="Currency"/>.</summary>
public sealed record VenueSummary(
    Guid Id, string Name, string Slug, string City, string Country, int Capacity, string HourlyRate, string? DailyRate,
    string Currency, string TimeZone, bool IsActive, Guid? ManagerId, IReadOnlyList<string> FeatureCodes);

/// <summary>A venue with its address, rates and features. <see cref="CanManage"/> says whether the caller may edit it.</summary>
public sealed record VenueResponse(
    Guid Id, string Name, string Slug, string? Description, string AddressLine1, string? AddressLine2, string City,
    string? Region, string? PostalCode, string Country, int Capacity, string HourlyRate, string? DailyRate, string Currency,
    string TimeZone, bool IsActive, Guid? ManagerId, bool CanManage, IReadOnlyList<VenueFeatureRef> Features,
    DateTime CreatedAt, DateTime UpdatedAt, string Version);

public sealed record VenueFeatureLinkCommand(Guid FeatureId, string? Notes);

public sealed record VenueCommand(
    string Name, string? Description, string AddressLine1, string? AddressLine2, string City, string? Region,
    string? PostalCode, string Country, int Capacity, decimal HourlyRate, decimal? DailyRate, string? Currency,
    string TimeZone, bool IsActive, IReadOnlyList<VenueFeatureLinkCommand> Features);

public sealed record VenueListQuery(
    string? City, int? MinCapacity, IReadOnlyList<string> FeatureCodes, bool? Active, Guid? ManagerId = null, bool Manageable = false);

public sealed record VenueFeatureResponse(Guid Id, string Code, string Name, int VenueCount);

public sealed record VenueBlockResponse(Guid Id, Guid VenueId, DateTime From, DateTime To, string Reason, DateTime CreatedAt);

public enum BusyKind
{
    Blocked,
    Reserved,
}

/// <summary>
/// A busy interval. Callers who cannot manage the venue get only <see cref="Kind"/>, <see cref="From"/> and
/// <see cref="To"/>; the other members are left out of the JSON (privacy: no reasons, events or organizers).
/// </summary>
public sealed record BusyInterval(
    BusyKind Kind,
    DateTime From,
    DateTime To,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ReservationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BookingStatus? ReservationStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EventId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventTitle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OrganizerName = null);

public sealed record AvailabilityResponse(Guid VenueId, DateTime From, DateTime To, bool Detailed, IReadOnlyList<BusyInterval> Busy);

public sealed record PriceEstimate(string Amount, string Currency, int Hours, int Days, PricingBasis Basis);

public sealed record VenueSearchQuery(DateTime From, DateTime To, int? MinCapacity, IReadOnlyList<string> FeatureCodes, string? City);

public sealed record VenueSearchResult(VenueSummary Venue, PriceEstimate Price);
