namespace EventFlow.Infrastructure.Common;

/// <summary>Explicit audit actions for events, registrations and check-in (Phase 05). Details never contain ticket codes, QR payloads or keys.</summary>
public static class EventAuditActions
{
    public const string StatusChanged = "event.status_changed";
    public const string EventCancelled = "event.cancelled";
    public const string RegistrationCreated = "registration.created";
    public const string RegistrationCancelled = "registration.cancelled";
    public const string RegistrationPromoted = "registration.promoted";
    public const string WaitlistJoined = "waitlist.joined";
    public const string WaitlistLeft = "waitlist.left";
    public const string CheckInScan = "checkin.scan";
    public const string AttendeesExported = "attendees.exported";
    public const string PlanningRequestSaved = "planning.request_saved";

    public const string EventEntity = "Event";
    public const string RegistrationEntity = "EventRegistration";
    public const string WaitlistEntity = "WaitlistEntry";
    public const string TicketEntity = "Ticket";
}
