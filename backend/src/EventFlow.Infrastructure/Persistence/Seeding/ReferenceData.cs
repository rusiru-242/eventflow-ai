using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;

namespace EventFlow.Infrastructure.Persistence.Seeding;

/// <summary>
/// Reference data seeded in every environment (docs/DATABASE_DESIGN.md §7.1). This is the single source of truth
/// for system roles, permission codes and the role → permission matrix; unit tests check it against the design.
/// </summary>
public static class ReferenceData
{
    public static class Roles
    {
        public const string Attendee = "Attendee";
        public const string EventOrganizer = "EventOrganizer";
        public const string VenueManager = "VenueManager";
        public const string ResourceManager = "ResourceManager";
        public const string EventApprover = "EventApprover";
        public const string SystemAdministrator = "SystemAdministrator";
    }

    public sealed record RoleDefinition(string Name, string Description);

    public sealed record PermissionDefinition(string Code, string Module, string Description);

    public sealed record NamedSlug(string Name, string Slug);

    public sealed record CodedName(string Code, string Name);

    public sealed record BudgetRuleDefinition(string Code, string Name, BudgetRuleType RuleType, RuleSeverity Severity, string Parameters);

    public sealed record ApprovalPolicyDefinition(
        string Name, ApprovalAppliesTo AppliesTo, string Condition, string RequiredRole, int MinApprovals, int SortOrder);

    public static IReadOnlyList<RoleDefinition> SystemRoles { get; } =
    [
        new(Roles.Attendee, "Registers for events and manages their own tickets."),
        new(Roles.EventOrganizer, "Creates and runs their own events."),
        new(Roles.VenueManager, "Manages venues, blocks and venue reservations."),
        new(Roles.ResourceManager, "Manages equipment, stock and allocations."),
        new(Roles.EventApprover, "Reviews and decides approval requests."),
        new(Roles.SystemAdministrator, "Full administrative access."),
    ];

    public static IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new("events.create", "events", "Create an event (as its organizer)"),
        new("events.read_own", "events", "View events you organize"),
        new("events.update_own", "events", "Edit your own events, including ticket types"),
        new("events.publish_own", "events", "Publish your own scheduled events"),
        new("events.cancel_own", "events", "Cancel your own events"),
        new("events.read_any", "events", "View any event, including private and draft events"),
        new("events.update_any", "events", "Edit or cancel any event"),
        new("event_categories.manage", "events", "Manage event categories"),
        new("planning.submit_own", "planning", "Submit AI planning requests for your own events"),
        new("proposals.read_own", "proposals", "View AI proposals for your own events"),
        new("proposals.read_any", "proposals", "View any AI proposal"),
        new("proposals.execute_own", "proposals", "Execute approved proposals for your own events"),
        new("proposals.execute_any", "proposals", "Execute any approved proposal"),
        new("registrations.create", "registrations", "Register for events"),
        new("registrations.manage_own", "registrations", "View and cancel your own registrations, tickets and waitlist entries"),
        new("attendees.read_own_events", "attendees", "View attendee lists of your own events"),
        new("attendees.read_any", "attendees", "View any attendee list"),
        new("checkin.perform_own_events", "checkin", "Check in attendees at your own events"),
        new("checkin.perform_any", "checkin", "Check in attendees at any event"),
        new("budgets.manage_own", "budgets", "Manage budgets and expenses of your own events"),
        new("budgets.read_any", "budgets", "View any budget"),
        new("budgets.manage_any", "budgets", "Manage any budget"),
        new("budget_rules.manage", "budgets", "Manage budget rules"),
        new("venues.read", "venues", "View venues, features, blocks and calendars"),
        new("venues.manage", "venues", "Manage venues, features and blocks"),
        new("reservations.read_any", "venues", "View all venue reservations"),
        new("reservations.confirm", "venues", "Confirm or release venue reservations"),
        new("equipment.read", "equipment", "View equipment, stock and units"),
        new("equipment.manage", "equipment", "Manage equipment categories, items, units and stock"),
        new("movements.record", "equipment", "Record equipment movements (check-out, return, damage, loss)"),
        new("allocations.read_any", "equipment", "View all resource allocations"),
        new("allocations.confirm", "equipment", "Confirm or release resource allocations"),
        new("approvals.decide_assigned", "approvals", "Decide approval requests assigned to your role (not your own events)"),
        new("approvals.override", "approvals", "Override an approval decision (audited)"),
        new("approval_policies.manage", "approvals", "Manage approval policies"),
        new("users.manage", "admin", "Manage users and their roles"),
        new("roles.manage", "admin", "Manage roles and role permissions"),
        new("settings.manage", "admin", "Manage system settings"),
        new("audit.read", "admin", "Read audit logs"),
        new("ai.monitor", "admin", "Monitor AI workflows, steps and tool calls"),
        new("contact_messages.manage", "admin", "Read and handle contact messages"),
    ];

    private static readonly string[] OwnRegistrations = ["registrations.create", "registrations.manage_own"];

    /// <summary>Role → permission codes (§7.1 matrix, including decision Q9). SystemAdministrator gets every code.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> RolePermissions { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [Roles.Attendee] = [.. OwnRegistrations],
            [Roles.EventOrganizer] =
            [
                "events.create", "events.read_own", "events.update_own", "events.publish_own", "events.cancel_own",
                "planning.submit_own", "proposals.read_own", "proposals.execute_own", .. OwnRegistrations,
                "attendees.read_own_events", "checkin.perform_own_events", "budgets.manage_own",
                "venues.read", "equipment.read", // Q9
            ],
            [Roles.VenueManager] =
            [
                .. OwnRegistrations, "checkin.perform_any", "venues.read", "venues.manage",
                "reservations.read_any", "reservations.confirm",
            ],
            [Roles.ResourceManager] =
            [
                .. OwnRegistrations, "equipment.read", "equipment.manage", "movements.record",
                "allocations.read_any", "allocations.confirm",
            ],
            [Roles.EventApprover] =
            [
                "events.read_any", "proposals.read_any", "proposals.execute_any", .. OwnRegistrations,
                "budgets.read_any", "venues.read", "reservations.read_any", "equipment.read",
                "allocations.read_any", "approvals.decide_assigned",
            ],
            [Roles.SystemAdministrator] = [.. Permissions.Select(p => p.Code)],
        };

    public static IReadOnlyList<NamedSlug> EventCategories { get; } =
    [
        new("Conference", "conference"),
        new("Workshop", "workshop"),
        new("Seminar", "seminar"),
        new("Meetup", "meetup"),
        new("Networking", "networking"),
        new("Exhibition", "exhibition"),
        new("Concert", "concert"),
        new("Sports", "sports"),
        new("Training", "training"),
        new("Other", "other"),
    ];

    public static IReadOnlyList<CodedName> VenueFeatures { get; } =
    [
        new("PROJECTOR", "Projector"),
        new("PA_SYSTEM", "PA system"),
        new("WIFI", "Wi-Fi"),
        new("WHEELCHAIR_ACCESS", "Wheelchair access"),
        new("PARKING", "Parking"),
        new("STAGE", "Stage"),
        new("AIR_CONDITIONING", "Air conditioning"),
        new("CATERING_KITCHEN", "Catering kitchen"),
        new("OUTDOOR_AREA", "Outdoor area"),
        new("LIVE_STREAMING", "Live-streaming setup"),
    ];

    public static IReadOnlyList<string> EquipmentCategories { get; } =
    [
        "Audio", "Video & Projection", "Lighting", "Furniture", "Staging", "IT & Networking", "Signage", "Power",
    ];

    public static IReadOnlyList<BudgetRuleDefinition> BudgetRules { get; } =
    [
        new("TOTAL_WITHIN_LIMIT", "Total within limit", BudgetRuleType.TotalWithinLimit, RuleSeverity.Blocking, "{}"),
        new("VENUE_SHARE_MAX", "Venue share at most 50%", BudgetRuleType.CategoryShareMax, RuleSeverity.Warning,
            """{"category":"Venue","maxPercent":50}"""),
        new("SINGLE_ITEM_MAX_SHARE", "Single item at most 40% of total", BudgetRuleType.ItemAmountMax, RuleSeverity.Warning,
            """{"maxPercentOfTotal":40}"""),
        new("CONTINGENCY_MIN", "Contingency at least 5%", BudgetRuleType.ContingencyMin, RuleSeverity.Warning,
            """{"category":"Other","minPercent":5}"""),
    ];

    public const string HighValuePolicyName = "High-value proposal";
    public const string StandardPolicyName = "Standard proposal";
    public const string ManualEventPolicyName = "Manual event";

    /// <summary>Budget total (in the event's budget currency) above which the High-value policy applies.</summary>
    public const decimal HighValueThreshold = 1_000_000m;

    public static IReadOnlyList<ApprovalPolicyDefinition> ApprovalPolicies { get; } =
    [
        new(HighValuePolicyName, ApprovalAppliesTo.Proposal,
            """{"all":[{"field":"budget.total","op":"gt","value":1000000}]}""", Roles.EventApprover, 2, 10),
        new(StandardPolicyName, ApprovalAppliesTo.Proposal, "{}", Roles.EventApprover, 1, 100),
        new(ManualEventPolicyName, ApprovalAppliesTo.ManualEvent, "{}", Roles.EventApprover, 1, 100),
    ];

    public const string DefaultCurrencyKey = "currency.default";

    /// <summary>System settings; values are JSON (jsonb).</summary>
    public static IReadOnlyDictionary<string, string> SystemSettings { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DefaultCurrencyKey] = "\"LKR\"",
        };
}
