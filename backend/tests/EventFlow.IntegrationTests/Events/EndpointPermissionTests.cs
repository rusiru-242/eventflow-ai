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
/// Every Phase 05 endpoint, the permissions that let a caller in, and a sweep of all six demo roles against them:
/// a role is refused with 403 exactly when it holds none of the endpoint's permissions (DATABASE_DESIGN.md §7).
/// Ownership (404 for other people's records) is tested per feature in the other test classes.
/// </summary>
public class EndpointPermissionTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Id = "00000000-0000-0000-0000-0000000000aa";
    private const string Anonymous = "anonymous";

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
    private static readonly (string Method, string Route, string[] Permissions)[] Catalog =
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
        ("GET", "me/waitlist", [Permissions.Registrations.ManageOwn]),
        ("GET", "tickets/{id:guid}/qr", [Permissions.Registrations.ManageOwn]),
        ("POST", "checkins/scan", [Permissions.Checkin.PerformOwnEvents, Permissions.Checkin.PerformAny]),
    ];

    private static readonly string[] Phase05Prefixes =
        ["event-categories", "events", "registrations", "waitlist", "me/registrations", "me/tickets", "me/waitlist", "tickets", "checkins"];

    [Fact]
    public void The_catalog_lists_every_phase_05_endpoint_with_its_policy()
    {
        _ = fixture.Client();
        var endpoints = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => (Endpoint: e, Route: (e.RoutePattern.RawText ?? "").Replace("/api/v{version:apiVersion}/", "", StringComparison.Ordinal)))
            .Where(e => Phase05Prefixes.Any(p => e.Route == p || e.Route.StartsWith(p + "/", StringComparison.Ordinal)))
            .ToList();

        var actual = endpoints.SelectMany(e => e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods
                .Select(m => (Method: m, e.Route, Policy: PolicyOf(e.Endpoint))))
            .ToList();

        actual.Select(a => (a.Method, a.Route)).Should().BeEquivalentTo(Catalog.Select(c => (c.Method, c.Route)),
            "every Phase 05 endpoint must be in the catalog (and so in the role sweep below)");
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
            .Replace("{eventId:guid}", Id, StringComparison.Ordinal).Replace("{slug}", "no-such-event", StringComparison.Ordinal);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(url, UriKind.Relative));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (method is "POST" or "PUT")
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(new { });
        }

        var response = await fixture.Client().SendAsync(request);

        var allowed = permissions.Contains(Anonymous)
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

        return [.. endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>()
            .SelectMany(p => p.Split('|'))];
    }
}
