namespace EventFlow.Application.Authorization;

/// <summary>
/// The 41 permission codes (docs/DATABASE_DESIGN.md §7.1). Endpoints use them as policy names, for example
/// <c>.RequireAuthorization(Permissions.Events.Create)</c>. A unit test checks they match the seeded codes exactly.
/// </summary>
public static class Permissions
{
    public static class Events
    {
        /// <summary>Create an event (as its organizer).</summary>
        public const string Create = "events.create";

        /// <summary>View events you organize.</summary>
        public const string ReadOwn = "events.read_own";

        /// <summary>Edit your own events, including ticket types.</summary>
        public const string UpdateOwn = "events.update_own";

        /// <summary>Publish your own scheduled events.</summary>
        public const string PublishOwn = "events.publish_own";

        /// <summary>Cancel your own events.</summary>
        public const string CancelOwn = "events.cancel_own";

        /// <summary>View any event, including private and draft events.</summary>
        public const string ReadAny = "events.read_any";

        /// <summary>Edit or cancel any event.</summary>
        public const string UpdateAny = "events.update_any";
    }

    public static class EventCategories
    {
        /// <summary>Manage event categories.</summary>
        public const string Manage = "event_categories.manage";
    }

    public static class Planning
    {
        /// <summary>Submit AI planning requests for your own events.</summary>
        public const string SubmitOwn = "planning.submit_own";
    }

    public static class Proposals
    {
        /// <summary>View AI proposals for your own events.</summary>
        public const string ReadOwn = "proposals.read_own";

        /// <summary>View any AI proposal.</summary>
        public const string ReadAny = "proposals.read_any";

        /// <summary>Execute approved proposals for your own events.</summary>
        public const string ExecuteOwn = "proposals.execute_own";

        /// <summary>Execute any approved proposal.</summary>
        public const string ExecuteAny = "proposals.execute_any";
    }

    public static class Registrations
    {
        /// <summary>Register for events.</summary>
        public const string Create = "registrations.create";

        /// <summary>View and cancel your own registrations, tickets and waitlist entries.</summary>
        public const string ManageOwn = "registrations.manage_own";
    }

    public static class Attendees
    {
        /// <summary>View attendee lists of your own events.</summary>
        public const string ReadOwnEvents = "attendees.read_own_events";

        /// <summary>View any attendee list.</summary>
        public const string ReadAny = "attendees.read_any";
    }

    public static class Checkin
    {
        /// <summary>Check in attendees at your own events.</summary>
        public const string PerformOwnEvents = "checkin.perform_own_events";

        /// <summary>Check in attendees at any event.</summary>
        public const string PerformAny = "checkin.perform_any";
    }

    public static class Budgets
    {
        /// <summary>Manage budgets and expenses of your own events.</summary>
        public const string ManageOwn = "budgets.manage_own";

        /// <summary>View any budget.</summary>
        public const string ReadAny = "budgets.read_any";

        /// <summary>Manage any budget.</summary>
        public const string ManageAny = "budgets.manage_any";
    }

    public static class BudgetRules
    {
        /// <summary>Manage budget rules.</summary>
        public const string Manage = "budget_rules.manage";
    }

    public static class Venues
    {
        /// <summary>View venues, features, blocks and calendars.</summary>
        public const string Read = "venues.read";

        /// <summary>Manage venues, features and blocks.</summary>
        public const string Manage = "venues.manage";
    }

    public static class Reservations
    {
        /// <summary>View all venue reservations.</summary>
        public const string ReadAny = "reservations.read_any";

        /// <summary>Confirm or release venue reservations.</summary>
        public const string Confirm = "reservations.confirm";
    }

    public static class Equipment
    {
        /// <summary>View equipment, stock and units.</summary>
        public const string Read = "equipment.read";

        /// <summary>Manage equipment categories, items, units and stock.</summary>
        public const string Manage = "equipment.manage";
    }

    public static class Movements
    {
        /// <summary>Record equipment movements (check-out, return, damage, loss).</summary>
        public const string Record = "movements.record";
    }

    public static class Allocations
    {
        /// <summary>View all resource allocations.</summary>
        public const string ReadAny = "allocations.read_any";

        /// <summary>Confirm or release resource allocations.</summary>
        public const string Confirm = "allocations.confirm";
    }

    public static class Approvals
    {
        /// <summary>Decide approval requests assigned to your role (not your own events).</summary>
        public const string DecideAssigned = "approvals.decide_assigned";

        /// <summary>Override an approval decision (audited).</summary>
        public const string Override = "approvals.override";
    }

    public static class ApprovalPolicies
    {
        /// <summary>Manage approval policies.</summary>
        public const string Manage = "approval_policies.manage";
    }

    public static class Users
    {
        /// <summary>Manage users and their roles.</summary>
        public const string Manage = "users.manage";
    }

    public static class Roles
    {
        /// <summary>Manage roles and role permissions.</summary>
        public const string Manage = "roles.manage";
    }

    public static class Settings
    {
        /// <summary>Manage system settings.</summary>
        public const string Manage = "settings.manage";
    }

    public static class Audit
    {
        /// <summary>Read audit logs.</summary>
        public const string Read = "audit.read";
    }

    public static class Ai
    {
        /// <summary>Monitor AI workflows, steps and tool calls.</summary>
        public const string Monitor = "ai.monitor";
    }

    public static class ContactMessages
    {
        /// <summary>Read and handle contact messages.</summary>
        public const string Manage = "contact_messages.manage";
    }

    /// <summary>Every permission code, in seed order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Events.Create,
        Events.ReadOwn,
        Events.UpdateOwn,
        Events.PublishOwn,
        Events.CancelOwn,
        Events.ReadAny,
        Events.UpdateAny,
        EventCategories.Manage,
        Planning.SubmitOwn,
        Proposals.ReadOwn,
        Proposals.ReadAny,
        Proposals.ExecuteOwn,
        Proposals.ExecuteAny,
        Registrations.Create,
        Registrations.ManageOwn,
        Attendees.ReadOwnEvents,
        Attendees.ReadAny,
        Checkin.PerformOwnEvents,
        Checkin.PerformAny,
        Budgets.ManageOwn,
        Budgets.ReadAny,
        Budgets.ManageAny,
        BudgetRules.Manage,
        Venues.Read,
        Venues.Manage,
        Reservations.ReadAny,
        Reservations.Confirm,
        Equipment.Read,
        Equipment.Manage,
        Movements.Record,
        Allocations.ReadAny,
        Allocations.Confirm,
        Approvals.DecideAssigned,
        Approvals.Override,
        ApprovalPolicies.Manage,
        Users.Manage,
        Roles.Manage,
        Settings.Manage,
        Audit.Read,
        Ai.Monitor,
        ContactMessages.Manage,
    ];

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    /// <summary>True if <paramref name="code"/> is one of the permission codes (case-sensitive).</summary>
    public static bool IsKnown(string? code) => code is not null && Known.Contains(code);
}
