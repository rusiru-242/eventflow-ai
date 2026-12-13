using EventFlow.Domain.Attendance;

namespace EventFlow.Infrastructure.Attendance;

public sealed record EventRef(Guid Id, string Title, string Slug, DateTime? StartsAt, DateTime? EndsAt, string TimeZone);

public sealed record RegistrationResponse(
    Guid Id, EventRef Event, Guid TicketTypeId, string TicketTypeName, RegistrationStatus Status, DateTime RegisteredAt,
    DateTime? CancelledAt, Guid? TicketId, TicketStatus? TicketStatus);

/// <summary>A ticket without its code: the code is a secret that only goes into the signed QR payload.</summary>
public sealed record TicketResponse(
    Guid Id, Guid RegistrationId, EventRef Event, string TicketTypeName, TicketStatus Status, DateTime IssuedAt);

public sealed record WaitlistResponse(
    Guid Id, EventRef Event, Guid TicketTypeId, string TicketTypeName, int Position, DateTime JoinedAt, DateTime? PromotedAt);

/// <summary>What an organizer sees about an attendee: no ticket code, no account details beyond name and email.</summary>
public sealed record AttendeeResponse(
    Guid RegistrationId, Guid UserId, string FirstName, string LastName, string Email, Guid TicketTypeId,
    string TicketTypeName, RegistrationStatus Status, DateTime RegisteredAt, DateTime? CancelledAt,
    TicketStatus? TicketStatus, DateTime? CheckedInAt);

public sealed record AttendeeQuery(string? Q, RegistrationStatus? Status);

/// <summary>
/// The attendee dashboard in one call: upcoming registrations (the next five by start time), how many tickets are valid,
/// active waitlist entries and unread notifications, with the latest notifications.
/// </summary>
public sealed record DashboardResponse(
    int UpcomingRegistrations, IReadOnlyList<RegistrationResponse> NextRegistrations, int ValidTickets, int WaitlistEntries,
    int UnreadNotifications, IReadOnlyList<Notifications.NotificationResponse> RecentNotifications);

