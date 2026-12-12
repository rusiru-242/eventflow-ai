namespace EventFlow.Domain.Events;

/// <summary>Event fields an organizer can edit with PUT /events/{id}.</summary>
[Flags]
public enum EventField
{
    None = 0,
    Title = 1,
    Description = 2,
    Category = 4,
    TimeZone = 8,
    ExpectedAttendance = 16,
    Visibility = 32,
    Schedule = 64,
    All = Title | Description | Category | TimeZone | ExpectedAttendance | Visibility | Schedule,
}

/// <summary>Which fields are editable in which status, and which statuses allow ticket-type changes.</summary>
public static class EventEditRules
{
    /// <summary>
    /// Draft and ChangesRequested: everything. Scheduled and Published: description and visibility only.
    /// Terminal statuses: nothing. While planning or under review (owned by a workflow): nothing.
    /// </summary>
    public static EventField EditableFields(EventStatus status) => status switch
    {
        EventStatus.Draft or EventStatus.ChangesRequested => EventField.All,
        EventStatus.Scheduled or EventStatus.Published => EventField.Description | EventField.Visibility,
        _ => EventField.None,
    };

    /// <summary>Ticket types can be created, edited and deleted in these statuses.</summary>
    public static bool TicketTypesEditable(EventStatus status) =>
        status is EventStatus.Draft or EventStatus.ChangesRequested or EventStatus.Approved or EventStatus.Scheduled;

    /// <summary>In Published only capacity increases and sales-window extensions are allowed.</summary>
    public static bool TicketTypesExtendable(EventStatus status) => status == EventStatus.Published;
}
