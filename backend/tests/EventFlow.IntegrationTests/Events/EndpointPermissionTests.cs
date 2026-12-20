using System.Net;
using EventFlow.Application.Authorization;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Events;

/// <summary>
/// Every feature endpoint (Phases 05–08), the permissions that let a caller in, and a sweep of all six demo roles against them:
/// a role is refused with 403 exactly when it holds none of the endpoint's permissions (DATABASE_DESIGN.md §7).
/// Ownership (404 for other people's records) and venue scoping (403) are tested per feature in the other test classes.
/// </summary>
public class EndpointPermissionTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Id = "00000000-0000-0000-0000-0000000000aa";
    internal const string Anonymous = "anonymous";

    /// <summary>Any signed-in user (the fallback policy): the endpoint only touches the caller's own data.</summary>
    internal const string Authenticated = "authenticated";

    /// <summary>Only the AI service's token: every user, whatever the role, is unauthenticated there.</summary>
    internal const string ReadContext = "service:ai.read_context";
    internal const string SubmitProposal = "service:ai.submit_proposal";

    private static readonly Dictionary<string, string> DemoUserByRole = new(StringComparer.Ordinal)
    {
        ["Attendee"] = EventKit.Attendee,
        ["EventOrganizer"] = EventKit.Organizer,
        ["VenueManager"] = EventKit.VenueManager,
        ["ResourceManager"] = EventKit.ResourceManager,
        ["EventApprover"] = EventKit.Approver,
        ["SystemAdministrator"] = EventKit.Admin,
    };

    /// <summary>(method, route pattern, permissions any one of which is enough; "anonymous" for public endpoints).</summary>
    internal static readonly (string Method, string Route, string[] Permissions)[] Catalog =
    [
        ("GET", "event-categories/", [Anonymous]),
        ("POST", "event-categories/", [Permissions.EventCategories.Manage]),
        ("PUT", "event-categories/{id:guid}", [Permissions.EventCategories.Manage]),
        ("GET", "events/public/", [Anonymous]),
        ("GET", "events/public/{slug}", [Anonymous]),
        ("POST", "events/", [Permissions.Events.Create]),
        ("GET", "events/mine", [Permissions.Events.ReadOwn]),
        ("GET", "events/{id:guid}", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("PUT", "events/{id:guid}", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("DELETE", "events/{id:guid}", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("POST", "events/{id:guid}/transitions", [Permissions.Events.PublishOwn, Permissions.Events.CancelOwn, Permissions.Events.UpdateAny]),
        ("GET", "events/{id:guid}/history", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("GET", "events/{eventId:guid}/ticket-types/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("GET", "events/{eventId:guid}/ticket-types/{id:guid}", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("POST", "events/{eventId:guid}/ticket-types/", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("PUT", "events/{eventId:guid}/ticket-types/{id:guid}", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("DELETE", "events/{eventId:guid}/ticket-types/{id:guid}", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("POST", "events/{eventId:guid}/registrations", [Permissions.Registrations.Create]),
        ("POST", "events/{eventId:guid}/waitlist", [Permissions.Registrations.Create]),
        ("GET", "events/{eventId:guid}/attendees", [Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny]),
        ("DELETE", "registrations/{id:guid}", [Permissions.Registrations.ManageOwn]),
        ("DELETE", "waitlist/{id:guid}", [Permissions.Registrations.ManageOwn]),
        ("GET", "me/registrations", [Permissions.Registrations.ManageOwn]),
        ("GET", "me/tickets", [Permissions.Registrations.ManageOwn]),
        ("GET", "me/tickets/{id:guid}", [Permissions.Registrations.ManageOwn]),
        ("GET", "me/waitlist", [Permissions.Registrations.ManageOwn]),
        ("GET", "tickets/{id:guid}/qr", [Permissions.Registrations.ManageOwn]),
        ("POST", "checkins/scan", [Permissions.Checkin.PerformOwnEvents, Permissions.Checkin.PerformAny]),

        // Phase 06: venues, features, blocks, availability, search and reservations
        ("GET", "venues/", [Permissions.Venues.Read]),
        ("GET", "venues/search", [Permissions.Venues.Read]),
        ("GET", "venues/{id:guid}/availability", [Permissions.Venues.Read]),
        ("GET", "venues/{id:guid}", [Permissions.Venues.Read]),
        ("POST", "venues/", [Permissions.Venues.Manage]),
        ("PUT", "venues/{id:guid}", [Permissions.Venues.Manage]),
        ("PUT", "venues/{id:guid}/manager", [Permissions.Users.Manage]),
        ("DELETE", "venues/{id:guid}", [Permissions.Venues.Manage]),
        ("GET", "venues/{id:guid}/blocks/", [Permissions.Venues.Manage]),
        ("POST", "venues/{id:guid}/blocks/", [Permissions.Venues.Manage]),
        ("DELETE", "venues/{id:guid}/blocks/{blockId:guid}", [Permissions.Venues.Manage]),
        ("GET", "venue-features/", [Permissions.Venues.Read]),
        ("POST", "venue-features/", [Permissions.Venues.Manage]),
        ("PUT", "venue-features/{id:guid}", [Permissions.Venues.Manage]),
        ("DELETE", "venue-features/{id:guid}", [Permissions.Venues.Manage]),
        ("POST", "events/{eventId:guid}/reservations/", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("GET", "events/{eventId:guid}/reservations/",
            [Permissions.Events.ReadOwn, Permissions.Events.ReadAny, Permissions.Reservations.ReadAny]),
        ("GET", "reservations/", [Permissions.Reservations.ReadAny]),
        ("POST", "reservations/{id:guid}/confirm", [Permissions.Reservations.Confirm]),
        ("POST", "reservations/{id:guid}/release",
            [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny, Permissions.Reservations.Confirm]),
        ("POST", "reservations/{id:guid}/extend-hold", [Permissions.Reservations.Confirm]),

        // Phase 07: equipment catalogue, availability, allocations, movements and shortages
        ("GET", "equipment-categories/", [Permissions.Equipment.Read]),
        ("POST", "equipment-categories/", [Permissions.Equipment.Manage]),
        ("PUT", "equipment-categories/{id:guid}", [Permissions.Equipment.Manage]),
        ("DELETE", "equipment-categories/{id:guid}", [Permissions.Equipment.Manage]),
        ("GET", "equipment/", [Permissions.Equipment.Read]),
        ("GET", "equipment/availability", [Permissions.Equipment.Read]),
        ("GET", "equipment/{id:guid}", [Permissions.Equipment.Read]),
        ("GET", "equipment/{id:guid}/availability", [Permissions.Equipment.Read]),
        ("POST", "equipment/", [Permissions.Equipment.Manage]),
        ("PUT", "equipment/{id:guid}", [Permissions.Equipment.Manage]),
        ("DELETE", "equipment/{id:guid}", [Permissions.Equipment.Manage]),
        ("POST", "equipment/{id:guid}/stock-adjustments", [Permissions.Equipment.Manage]),
        ("GET", "equipment/{id:guid}/units/", [Permissions.Equipment.Read]),
        ("POST", "equipment/{id:guid}/units/", [Permissions.Equipment.Manage]),
        ("PUT", "equipment-units/{id:guid}", [Permissions.Equipment.Manage]),
        ("POST", "events/{eventId:guid}/allocations/", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("GET", "events/{eventId:guid}/allocations/",
            [Permissions.Events.ReadOwn, Permissions.Events.ReadAny, Permissions.Allocations.ReadAny]),
        ("GET", "allocations/", [Permissions.Allocations.ReadAny]),
        ("POST", "allocations/{id:guid}/confirm", [Permissions.Allocations.Confirm]),
        ("POST", "allocations/{id:guid}/release",
            [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny, Permissions.Allocations.Confirm]),
        ("POST", "allocations/{id:guid}/extend-hold", [Permissions.Allocations.Confirm]),
        ("POST", "allocations/{id:guid}/movements", [Permissions.Movements.Record]),
        ("GET", "allocations/{id:guid}/movements", [Permissions.Movements.Record, Permissions.Allocations.ReadAny]),
        ("GET", "resources/shortages", [Permissions.Allocations.ReadAny]),

        // Phase 08: budgets, items, suggestions, expenses, rules, policies, approvals and scheduling
        ("GET", "events/{eventId:guid}/budget/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny]),
        ("POST", "events/{eventId:guid}/budget/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("PUT", "events/{eventId:guid}/budget/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("GET", "events/{eventId:guid}/budget/evaluation",
            [Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny]),
        ("GET", "events/{eventId:guid}/budget/suggestions",
            [Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny]),
        ("POST", "events/{eventId:guid}/budget/suggestions/accept", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("POST", "events/{eventId:guid}/budget/items/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("PUT", "events/{eventId:guid}/budget/items/{itemId:guid}", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("DELETE", "events/{eventId:guid}/budget/items/{itemId:guid}", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("POST", "events/{eventId:guid}/expenses/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ManageAny]),
        ("GET", "events/{eventId:guid}/expenses/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny]),
        ("GET", "budget-rules/", [Permissions.BudgetRules.Manage, Permissions.Budgets.ReadAny]),
        ("GET", "budget-rules/{id:guid}", [Permissions.BudgetRules.Manage, Permissions.Budgets.ReadAny]),
        ("POST", "budget-rules/", [Permissions.BudgetRules.Manage]),
        ("PUT", "budget-rules/{id:guid}", [Permissions.BudgetRules.Manage]),
        ("GET", "approval-policies/", [Permissions.ApprovalPolicies.Manage]),
        ("GET", "approval-policies/{id:guid}", [Permissions.ApprovalPolicies.Manage]),
        ("POST", "approval-policies/", [Permissions.ApprovalPolicies.Manage]),
        ("PUT", "approval-policies/{id:guid}", [Permissions.ApprovalPolicies.Manage]),
        ("POST", "events/{eventId:guid}/submit-for-approval", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("POST", "events/{eventId:guid}/schedule", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("GET", "approvals/", [Permissions.Approvals.DecideAssigned]),
        ("GET", "approvals/{id:guid}", [Permissions.Approvals.DecideAssigned]),
        ("POST", "approvals/{id:guid}/decisions", [Permissions.Approvals.DecideAssigned, Permissions.Approvals.Override]),

        // Phase 09: notifications, preferences, dashboard, contact and the organizer's approvals list.
        ("GET", "notifications/", [Authenticated]),
        ("GET", "notifications/unread-count", [Authenticated]),
        ("POST", "notifications/{id:guid}/read", [Authenticated]),
        ("POST", "notifications/read-all", [Authenticated]),
        ("GET", "me/notification-preferences", [Authenticated]),
        ("PUT", "me/notification-preferences", [Authenticated]),
        ("GET", "me/dashboard", [Authenticated]),
        ("POST", "contact/", [Anonymous]),
        ("GET", "events/{eventId:guid}/approvals/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),

        // Phase 10: organizer dashboard, readiness and attendee export.
        ("GET", "organizer/dashboard", [Permissions.Events.ReadOwn]),
        ("GET", "events/{eventId:guid}/readiness", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("GET", "events/{eventId:guid}/attendees/export", [Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny]),

        // Phase 10: AI API contract v1 (planning requests are real; the rest answer 501 until the AI service is enabled).
        ("POST", "events/{eventId:guid}/planning-requests/", [Permissions.Planning.SubmitOwn]),
        ("GET", "events/{eventId:guid}/venue-shortlist/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("POST", "events/{eventId:guid}/venue-shortlist/runs", [Permissions.Planning.SubmitOwn]),
        ("GET", "events/{eventId:guid}/resource-proposal/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("POST", "events/{eventId:guid}/resource-proposal/runs", [Permissions.Planning.SubmitOwn]),
        ("POST", "events/{eventId:guid}/resource-proposal/allocations", [Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny]),
        ("GET", "events/{eventId:guid}/budget-check/", [Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny]),
        ("POST", "events/{eventId:guid}/budget-check/runs", [Permissions.Planning.SubmitOwn]),
        ("POST", "events/{eventId:guid}/budget-check/fixes", [Permissions.Budgets.ManageOwn]),
        ("GET", "events/{eventId:guid}/ai-workflow/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("POST", "events/{eventId:guid}/ai-workflow/stages", [Permissions.Planning.SubmitOwn]),
        ("POST", "events/{eventId:guid}/ai-workflow/cancel", [Permissions.Planning.SubmitOwn]),
        ("GET", "approvals/{id:guid}/ai-assistance", [Permissions.Approvals.DecideAssigned]),
        ("GET", "events/{eventId:guid}/planning-requests/", [Permissions.Events.ReadOwn, Permissions.Events.ReadAny]),
        ("GET", "ai/workflows/{id:guid}", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny]),
        ("GET", "ai/workflows/{id:guid}/steps", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny]),
        ("GET", "proposals/{id:guid}", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny]),
        ("GET", "proposals/{id:guid}/validation", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny]),
        ("POST", "proposals/{id:guid}/execute", [Permissions.Proposals.ExecuteOwn, Permissions.Proposals.ExecuteAny]),
        ("POST", "proposals/{id:guid}/accept", [Permissions.Planning.SubmitOwn]),
        ("POST", "proposals/{id:guid}/reject", [Permissions.Planning.SubmitOwn]),

        // Phase 13: AI runs for people, and the AI service's own endpoints.
        ("GET", "ai/runs/", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny, Permissions.Ai.Monitor]),
        ("GET", "ai/runs/{id:guid}", [Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny, Permissions.Ai.Monitor]),
        ("POST", "ai/runs/{id:guid}/cancel", [Permissions.Planning.SubmitOwn, Permissions.Ai.Monitor]),
        ("POST", "ai/runs/{id:guid}/retry", [Permissions.Planning.SubmitOwn, Permissions.Ai.Monitor]),
        ("GET", "ai/context/events/{eventId:guid}", [ReadContext]),
        ("GET", "ai/context/venues", [ReadContext]),
        ("GET", "ai/context/equipment", [ReadContext]),
        ("GET", "ai/context/budget-rules", [ReadContext]),
        ("POST", "ai/runs/{id:guid}/progress/", [SubmitProposal]),
        ("POST", "ai/proposals/", [SubmitProposal]),

        // Phase 12: push registrations of the signed-in user.
        ("GET", "me/devices", [Authenticated]),
        ("POST", "me/devices", [Authenticated]),
        ("DELETE", "me/devices/{id:guid}", [Authenticated]),

        // Phase 11: staff screens.
        ("GET", "events/", [Permissions.Events.ReadAny]),
        ("GET", "admin/overview",
            [Permissions.Events.ReadAny, Permissions.Users.Manage, Permissions.Roles.Manage, Permissions.Venues.Manage,
            Permissions.Equipment.Manage, Permissions.Approvals.DecideAssigned, Permissions.Approvals.Override,
            Permissions.Budgets.ReadAny, Permissions.BudgetRules.Manage, Permissions.ApprovalPolicies.Manage,
            Permissions.Audit.Read, Permissions.Settings.Manage, Permissions.Ai.Monitor, Permissions.ContactMessages.Manage]),
        ("GET", "admin/system-health", [Permissions.Settings.Manage, Permissions.Ai.Monitor]),
        ("GET", "users/", [Permissions.Users.Manage]),
        ("POST", "users/", [Permissions.Users.Manage]),
        ("GET", "users/{id:guid}", [Permissions.Users.Manage]),
        ("PUT", "users/{id:guid}/roles", [Permissions.Users.Manage]),
        ("POST", "users/{id:guid}/lock", [Permissions.Users.Manage]),
        ("POST", "users/{id:guid}/unlock", [Permissions.Users.Manage]),
        ("GET", "roles/", [Permissions.Roles.Manage]),
        ("GET", "roles/{id:guid}/permissions", [Permissions.Roles.Manage]),
        ("PUT", "roles/{id:guid}/permissions", [Permissions.Roles.Manage]),
        ("GET", "permissions/", [Permissions.Roles.Manage]),
        ("GET", "audit-logs/", [Permissions.Audit.Read]),
        ("GET", "audit-logs/{id:guid}", [Permissions.Audit.Read]),
        ("GET", "audit-logs/export", [Permissions.Audit.Read]),
        ("GET", "settings/", [Permissions.Settings.Manage]),
        ("PUT", "settings/", [Permissions.Settings.Manage]),
        ("GET", "budgets/", [Permissions.Budgets.ReadAny]),
        ("GET", "contact-messages/", [Permissions.ContactMessages.Manage]),
        ("POST", "contact-messages/{id:guid}/handle", [Permissions.ContactMessages.Manage]),
    ];

    private static readonly string[] FeaturePrefixes =
    [
        "admin", "users", "roles", "permissions", "audit-logs", "settings", "budgets", "contact-messages",
        "event-categories", "events", "registrations", "waitlist", "me/devices", "me/registrations", "me/tickets", "me/waitlist", "tickets", "checkins",
        "venues", "venue-features", "reservations",
        "equipment", "equipment-categories", "equipment-units", "allocations", "resources",
        "budget-rules", "approval-policies", "approvals",
        "notifications", "me/notification-preferences", "me/dashboard", "contact",
        "organizer", "ai", "proposals",
    ];

    [Fact]
    public void The_catalog_lists_every_feature_endpoint_with_its_policy()
    {
        _ = fixture.Client();
        var endpoints = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => (Endpoint: e, Route: (e.RoutePattern.RawText ?? "").Replace("/api/v{version:apiVersion}/", "", StringComparison.Ordinal)))
            .Where(e => FeaturePrefixes.Any(p => e.Route == p || e.Route.StartsWith(p + "/", StringComparison.Ordinal)))
            .ToList();

        var actual = endpoints.SelectMany(e => e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods
                .Select(m => (Method: m, e.Route, Policy: PolicyOf(e.Endpoint))))
            .ToList();

        actual.Select(a => (a.Method, a.Route)).Should().BeEquivalentTo(Catalog.Select(c => (c.Method, c.Route)),
            "every feature endpoint must be in the catalog (and so in the role sweep below)");
        foreach (var (method, route, policy) in actual)
        {
            var expected = Catalog.Single(c => c.Method == method && c.Route == route).Permissions;
            policy.Should().BeEquivalentTo(expected, $"{method} {route}");
        }
    }

    public static TheoryData<string, int> Sweep()
    {
        var data = new TheoryData<string, int>();
        foreach (var role in DemoUserByRole.Keys)
        {
            for (var i = 0; i < Catalog.Length; i++)
            {
                data.Add(role, i);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Sweep))]
    public async Task Roles_without_any_of_the_permissions_get_403_and_others_get_past_the_policy(string role, int index)
    {
        var (method, route, permissions) = Catalog[index];
        var token = (await fixture.DemoLoginAsync(DemoUserByRole[role])).AccessToken;
        var url = "/api/v1/" + route.Replace("{id:guid}", Id, StringComparison.Ordinal)
            .Replace("{eventId:guid}", Id, StringComparison.Ordinal).Replace("{blockId:guid}", Id, StringComparison.Ordinal)
            .Replace("{itemId:guid}", Id, StringComparison.Ordinal)
            .Replace("{slug}", "no-such-event", StringComparison.Ordinal);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(url, UriKind.Relative));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (method is "POST" or "PUT")
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(new { });
        }

        var response = await fixture.Client().SendAsync(request);

        if (permissions.Any(p => p.StartsWith("service:", StringComparison.Ordinal)))
        {
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"a user token must not work on {method} {route}");
            return;
        }

        var allowed = permissions.Contains(Anonymous) || permissions.Contains(Authenticated)
                      || permissions.Any(p => DesignMatrix.Read().Single(c => c.Role == role && c.Permission == p).Granted);
        if (allowed)
        {
            response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, $"{role} may call {method} {route}")
                .And.NotBe(HttpStatusCode.Unauthorized);
        }
        else
        {
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{role} lacks {string.Join(" / ", permissions)} for {method} {route}");
        }
    }

    private static string[] PolicyOf(RouteEndpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return [Anonymous];
        }

        string[] policies = [.. endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>()
            .SelectMany(p => p.Split('|'))];
        return policies.Length == 0 ? [Authenticated] : policies;
    }
}
