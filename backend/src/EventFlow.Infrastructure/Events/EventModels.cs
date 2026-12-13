using EventFlow.Domain.Events;

namespace EventFlow.Infrastructure.Events;

public sealed record CategoryRef(Guid Id, string Name, string Slug);

public sealed record EventCategoryResponse(Guid Id, string Name, string Slug, bool IsActive);

/// <summary>An event as its organizer or staff see it. <see cref="Version"/> is the ETag value (from xmin).</summary>
public sealed record EventResponse(
    Guid Id,
    string Title,
    string Slug,
    string? Description,
    EventStatus Status,
    CategoryRef Category,
    Guid OrganizerId,
    DateTime? StartsAt,
    DateTime? EndsAt,
    string TimeZone,
    int ExpectedAttendance,
    EventVisibility Visibility,
    DateTime? PublishedAt,
    DateTime? CancelledAt,
    string? CancellationReason,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<EventStatus> AvailableTransitions,
    string Version);

public sealed record EventSummary(
    Guid Id, string Title, string Slug, EventStatus Status, CategoryRef Category, DateTime? StartsAt, DateTime? EndsAt,
    string TimeZone, EventVisibility Visibility, DateTime UpdatedAt);

public sealed record EventHistoryEntry(EventStatus? FromStatus, EventStatus ToStatus, Guid? ChangedBy, string? Reason, DateTime ChangedAt);

/// <summary>
/// A card in the public listing. <c>venueCity</c> comes from the event's Confirmed venue reservation (null without one);
/// <c>seatsRemaining</c> and <c>priceFrom</c> from its ticket types (null when it has none). No organizer details.
/// </summary>
public sealed record PublicEventSummary(
    Guid Id, string Title, string Slug, string? Description, CategoryRef Category, DateTime StartsAt, DateTime EndsAt,
    string TimeZone, string? VenueCity, int? SeatsRemaining, string? PriceFrom, string? Currency);

public sealed record TicketTypeResponse(
    Guid Id, Guid EventId, string Name, string Price, string Currency, int Capacity, int Sold, int Remaining,
    DateTime? SalesStartsAt, DateTime? SalesEndsAt, string Version);

public sealed record PublicTicketType(
    Guid Id, string Name, string Price, string Currency, int Remaining, DateTime? SalesStartsAt, DateTime? SalesEndsAt,
    bool SalesOpen, bool SoldOut);

public sealed record PublicEventResponse(
    Guid Id, string Title, string Slug, string? Description, CategoryRef Category, DateTime StartsAt, DateTime EndsAt,
    string TimeZone, EventVisibility Visibility, string? VenueCity, IReadOnlyList<PublicTicketType> TicketTypes);

public sealed record CreateEventCommand(
    string Title, string? Description, Guid CategoryId, string TimeZone, int ExpectedAttendance, EventVisibility Visibility,
    DateTime? StartsAt, DateTime? EndsAt);

public sealed record UpdateEventCommand(
    string Title, string? Description, Guid CategoryId, string TimeZone, int ExpectedAttendance, EventVisibility Visibility,
    DateTime? StartsAt, DateTime? EndsAt);

public sealed record TicketTypeCommand(
    string Name, decimal Price, string? Currency, int Capacity, DateTime? SalesStartsAt, DateTime? SalesEndsAt);

public sealed record PublicEventQuery(string? Q, string? Category, DateTime? From, DateTime? To, bool Descending);

/// <summary>A row of the staff event list.</summary>
public sealed record EventAdminSummary(
    Guid Id, string Title, string Slug, EventStatus Status, CategoryRef Category, Guid OrganizerId, string? OrganizerName,
    DateTime? StartsAt, DateTime? EndsAt, string TimeZone, EventVisibility Visibility, DateTime UpdatedAt);

/// <summary>GET /events filters: title search, status, category slug, organizer and the start time's range.</summary>
public sealed record EventListQuery(
    string? Search, EventStatus? Status, string? Category, Guid? OrganizerId, DateTime? From, DateTime? To);

