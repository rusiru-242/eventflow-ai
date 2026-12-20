using System.Net;
using EventFlow.IntegrationTests.Ai;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Security;

/// <summary>
/// Object-level authorization (IDOR): organizer B holds every organizer permission, yet cannot see or change anything that belongs to
/// organizer A. A record B may not see answers 404 (never 403, so its existence is not leaked); the control reads prove the
/// records exist and A can reach them.
/// </summary>
public class ObjectLevelAccessTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const string Missing = "00000000-0000-0000-0000-0000000000aa";
    private readonly ApprovalKit kit = new(fixture);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (body is not null)
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(body);
        }

        return await kit.Client.SendAsync(request);
    }

    [Fact]
    public async Task Organizer_B_cannot_read_or_change_organizer_As_event_budget_tickets_ai_workflow_or_allocations()
    {
        var a = await kit.OrganizerAsync();
        var b = (await kit.Events.NewOrganizerAsync()).Token;
        var ev = await kit.Venues.DraftEventAsync(a, TimeSpan.FromDays(900), expectedAttendance: 80);
        (await kit.CreateBudgetAsync(ev.Id, "13000.00", a)).StatusCode.Should().Be(HttpStatusCode.Created);
        var line = await kit.ItemAsync(ev.Id, "Marketing", 10, "1000.00", a);
        var ticket = await kit.Events.AddTicketTypeAsync(ev.Id, token: a);
        var id = ev.Id;

        (HttpMethod, string, object?)[] reads =
        [
            (HttpMethod.Get, $"/api/v1/events/{id}", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/history", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/ticket-types/", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/ticket-types/{ticket["id"]!.GetValue<Guid>()}", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/attendees", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/budget", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/budget-check/", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/ai-workflow/", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/venue-shortlist/", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/resource-proposal/", null),
            (HttpMethod.Get, $"/api/v1/events/{id}/allocations/", null),
        ];
        foreach (var (method, url, body) in reads)
        {
            (await SendAsync(method, url, a, body)).StatusCode.Should().Be(HttpStatusCode.OK, $"control: the owner reads {url}");
            (await SendAsync(method, url, b, body)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"{method} {url} must not reveal A's event to B");
        }

        var lineId = line["id"]!.GetValue<Guid>();
        (HttpMethod, string, object?)[] writes =
        [
            (HttpMethod.Put, $"/api/v1/events/{id}", new { title = "Hijacked" }),
            (HttpMethod.Delete, $"/api/v1/events/{id}", null),
            (HttpMethod.Post, $"/api/v1/events/{id}/transitions", new { to = "Cancelled", reason = "x" }),
            (HttpMethod.Post, $"/api/v1/events/{id}/ticket-types", new { name = "Free", price = "0.00", capacity = 1000 }),
            (HttpMethod.Put, $"/api/v1/events/{id}/ticket-types/{ticket["id"]!.GetValue<Guid>()}", new { name = "Free", price = "0.00", capacity = 1000 }),
            (HttpMethod.Put, $"/api/v1/events/{id}/budget", new { totalLimit = "999999.00" }),
            (HttpMethod.Post, $"/api/v1/events/{id}/budget/items", new { category = "Other", description = "x", quantity = 1, unitCost = "1.00" }),
            (HttpMethod.Put, $"/api/v1/events/{id}/budget/items/{lineId}", new { category = "Other", description = "x", quantity = 1, unitCost = "1.00" }),
            (HttpMethod.Delete, $"/api/v1/events/{id}/budget/items/{lineId}", null),
            (HttpMethod.Post, $"/api/v1/events/{id}/budget-check/runs", null),
            (HttpMethod.Post, $"/api/v1/events/{id}/budget-check/fixes", new { fixId = "reduce_quantity:x" }),
            (HttpMethod.Post, $"/api/v1/events/{id}/ai-workflow/stages", new { kinds = new[] { "venue_search" } }),
            (HttpMethod.Post, $"/api/v1/events/{id}/ai-workflow/cancel", null),
            (HttpMethod.Post, $"/api/v1/events/{id}/venue-shortlist/runs", new { }),
            (HttpMethod.Post, $"/api/v1/events/{id}/resource-proposal/runs", new { }),
            (HttpMethod.Post, $"/api/v1/events/{id}/allocations", new { items = Array.Empty<object>(), from = "2030-01-01T00:00:00Z", to = "2030-01-01T02:00:00Z" }),
            (HttpMethod.Post, $"/api/v1/events/{id}/planning-requests", new { objectives = "take over" }),
        ];
        foreach (var (method, url, body) in writes)
        {
            var response = await SendAsync(method, url, b, body, ifMatch: "\"1\"");
            response.StatusCode.Should().BeOneOf([HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.NotImplemented],
                $"B must not {method} {url} (400: the body was rejected, 501: AI is not enabled in this host; either way nothing ran)");
            ((int)response.StatusCode).Should().BeGreaterThanOrEqualTo(400);
        }

        // None of it changed anything.
        (await kit.BudgetAsync(id, a))["planned"]!.GetValue<string>().Should().Be("10000.00");
        (await SendAsync(HttpMethod.Get, $"/api/v1/events/{id}", a)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_registration_ticket_or_waitlist_entry_belongs_to_its_owner_only()
    {
        var owner = await kit.Events.NewUserAsync();
        var other = await kit.Events.NewUserAsync();
        var (eventId, ticketTypeId) = await kit.Events.PublishedEventAsync();
        var registration = await EventKit.JsonAsync(await kit.Events.RegisterAsync(eventId, ticketTypeId, owner.Token));
        var id = registration["id"]!.GetValue<Guid>();

        (await SendAsync(HttpMethod.Delete, $"/api/v1/registrations/{id}", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Get, $"/api/v1/me/registrations", other.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var theirs = await EventKit.JsonAsync(await SendAsync(HttpMethod.Get, "/api/v1/me/registrations", other.Token));
        theirs.ToJsonString().Should().NotContain(id.ToString(), "the list holds only the caller's registrations");
        (await SendAsync(HttpMethod.Delete, $"/api/v1/waitlist/{Missing}", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The organizer of ANOTHER event cannot list this event's attendees either.
        var rival = (await kit.Events.NewOrganizerAsync()).Token;
        (await SendAsync(HttpMethod.Get, $"/api/v1/events/{eventId}/attendees", rival)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Get, $"/api/v1/events/{eventId}/attendees", await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AI_runs_and_proposals_are_visible_and_actionable_only_by_the_events_owner()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, runId, proposalId, owner, _) = await ai.SubmitPlanAsync();
        var rival = (await new EventKit(fixture).NewOrganizerAsync()).Token;

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, string token, object? body = null)
        {
            using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            if (body is not null)
            {
                request.Content = System.Net.Http.Json.JsonContent.Create(body);
            }

            return await ai.Client.SendAsync(request);
        }

        foreach (var url in new[] { $"/api/v1/ai/runs/{runId}", $"/api/v1/proposals/{proposalId}", $"/api/v1/proposals/{proposalId}/validation" })
        {
            (await Send(HttpMethod.Get, url, owner)).StatusCode.Should().Be(HttpStatusCode.OK, $"control: the owner reads {url}");
            (await Send(HttpMethod.Get, url, rival)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"{url} must not reveal the owner's AI data");
        }

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Post, $"/api/v1/proposals/{proposalId}/accept"), (HttpMethod.Post, $"/api/v1/proposals/{proposalId}/reject"),
                     (HttpMethod.Post, $"/api/v1/proposals/{proposalId}/execute"), (HttpMethod.Post, $"/api/v1/ai/runs/{runId}/cancel"),
                 })
        {
            var refused = await Send(method, url, rival, new { reason = "no" });
            ((int)refused.StatusCode).Should().BeGreaterThanOrEqualTo(400, $"{url} must not succeed for another organizer");
        }

        (await Send(HttpMethod.Get, $"/api/v1/events/{eventId}/ai-workflow/", rival)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
