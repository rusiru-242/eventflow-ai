using System.Net;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Events;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Events;

/// <summary>§7 tests 1–4: state machine, ownership (404), ETag/If-Match, edit rules and the public listing.</summary>
public class EventLifecycleTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit kit = new(fixture);

    [Fact]
    public async Task Create_makes_a_draft_with_a_unique_slug_history_and_etag()
    {
        var title = $"Harbour Jazz Night {Guid.NewGuid():N}"[..30];
        var first = await kit.CreateEventAsync(title: title);
        var second = await kit.CreateEventAsync(title: title);

        first["status"]!.GetValue<string>().Should().Be("Draft");
        var slug = SlugGenerator.From(title);
        first["slug"]!.GetValue<string>().Should().Be(slug);
        second["slug"]!.GetValue<string>().Should().Be(slug + "-2");

        var id = first["id"]!.GetValue<Guid>();
        var get = await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{id}", await kit.TokenAsync(EventKit.Organizer));
        get.Headers.ETag!.Tag.Should().Be($"\"{first["version"]!.GetValue<string>()}\"");
        var history = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{id}/history",
            await kit.TokenAsync(EventKit.Organizer)));
        history.AsArray().Should().ContainSingle();
        history[0]!["toStatus"]!.GetValue<string>().Should().Be("Draft");
    }

    [Fact]
    public async Task Create_rejects_times_without_a_utc_offset()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        foreach (var bad in new[] { "2030-01-01T10:00:00", "2030-01-01T10:00:00+05:30" })
        {
            var response = await AuthApi.PostAsync(kit.Client, "/api/v1/events", new
            {
                title = "Bad time", categoryId = await kit.CategoryIdAsync(), startsAt = bad, endsAt = "2030-01-01T12:00:00Z",
            }, token);
            await EventKit.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.BadRequest);
        }
    }

    [Fact]
    public async Task Create_rejects_windows_time_zone_ids_and_inactive_categories()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var response = await AuthApi.PostAsync(kit.Client, "/api/v1/events",
            new { title = "TZ", categoryId = await kit.CategoryIdAsync(), timeZone = "Sri Lanka Standard Time" }, token);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        response = await AuthApi.PostAsync(kit.Client, "/api/v1/events", new { title = "Cat", categoryId = Guid.NewGuid() }, token);
        await EventKit.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Validation);
    }

    [Theory]
    [InlineData("Draft", "Cancelled")]
    [InlineData("Scheduled", "Published")]
    [InlineData("Scheduled", "Cancelled")]
    [InlineData("Published", "Cancelled")]
    public async Task Exposed_transitions_succeed_and_write_history_and_audit(string from, string to)
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var id = await EventInStatusAsync(Enum.Parse<EventStatus>(from));

        var response = await kit.TransitionAsync(id, to, token, reason: "test");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(response))["status"]!.GetValue<string>().Should().Be(to);

        await fixture.Database.WithDbAsync(async db =>
        {
            var last = await db.EventStatusHistory.Where(h => h.EventId == id).OrderByDescending(h => h.ChangedAt).FirstAsync();
            last.FromStatus.Should().Be(Enum.Parse<EventStatus>(from));
            last.ToStatus.Should().Be(Enum.Parse<EventStatus>(to));
            last.Reason.Should().Be("test");
            (await db.AuditLogs.CountAsync(a => a.Action == "event.status_changed" && a.EntityId == id.ToString()))
                .Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public async Task Published_to_completed_needs_the_event_to_have_ended()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var (future, _) = await kit.PublishedEventAsync();
        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(future, "Completed", token),
            HttpStatusCode.Conflict, ProblemTypes.TransitionGuardFailed);

        // An event that already ended (dates in the past are allowed for drafts).
        var (past, _) = await kit.PublishedEventAsync(startsIn: TimeSpan.FromHours(-5), duration: TimeSpan.FromHours(2));
        var completed = await kit.TransitionAsync(past, "Completed", token);
        completed.StatusCode.Should().Be(HttpStatusCode.OK, await completed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Every_transition_in_the_table_succeeds_through_the_status_changer()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var changer = scope.ServiceProvider.GetRequiredService<EventStatusChanger>();
        foreach (var transition in EventStateMachine.Transitions)
        {
            var id = await EventInStatusAsync(transition.From);
            if (transition.To == EventStatus.Completed)
            {
                await fixture.Database.ExecuteAsync(
                    $"UPDATE events SET starts_at = now() - interval '3 hours', ends_at = now() - interval '1 hour' WHERE id = '{id}'");
            }

            var actor = transition.Actors.HasFlag(TransitionActor.System) ? TransitionActor.System : TransitionActor.Admin;
            var ev = await changer.ChangeAsync(id, transition.To, actor, reason: null);
            ev.Status.Should().Be(transition.To, $"{transition.From} → {transition.To}");
            (await fixture.Database.WithDbAsync(db => db.EventStatusHistory.CountAsync(h => h.EventId == id && h.ToStatus == transition.To
                && h.FromStatus == transition.From))).Should().Be(1);
        }
    }

    [Fact]
    public async Task Disallowed_and_not_yet_exposed_transitions_are_409()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var draft = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();

        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(draft, "Published", token),
            HttpStatusCode.Conflict, ProblemTypes.InvalidTransition);
        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(draft, "Completed", token),
            HttpStatusCode.Conflict, ProblemTypes.InvalidTransition);
        // Legal in the table, but owned by the planning phase.
        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(draft, "Submitted", token),
            HttpStatusCode.Conflict, ProblemTypes.TransitionNotAvailable);

        var cancelled = await EventInStatusAsync(EventStatus.Cancelled);
        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(cancelled, "Published", token),
            HttpStatusCode.Conflict, ProblemTypes.InvalidTransition);

        var scheduled = await EventInStatusAsync(EventStatus.Scheduled, withTicketType: false);
        await EventKit.ShouldBeProblemAsync(await kit.TransitionAsync(scheduled, "Published", token),
            HttpStatusCode.Conflict, ProblemTypes.TransitionGuardFailed);
    }

    [Fact]
    public async Task Status_changer_rejects_actors_the_table_does_not_allow()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var changer = scope.ServiceProvider.GetRequiredService<EventStatusChanger>();
        var id = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        await kit.MoveInternallyAsync(id, EventStatus.UnderReview);

        var act = () => changer.ChangeAsync(id, EventStatus.Approved, TransitionActor.Organizer, null);
        (await act.Should().ThrowAsync<ProblemException>()).Which.Slug.Should().Be(ProblemTypes.InvalidTransition);
    }

    [Fact]
    public async Task Other_organizers_get_404_and_roles_without_the_permission_get_403()
    {
        var id = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        var other = await kit.NewOrganizerAsync();
        var attendee = await kit.TokenAsync(EventKit.Attendee);

        foreach (var url in new[] { $"/api/v1/events/{id}", $"/api/v1/events/{id}/history", $"/api/v1/events/{id}/ticket-types" })
        {
            (await AuthApi.GetAsync(kit.Client, url, other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound, url);
            (await AuthApi.GetAsync(kit.Client, url, attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden, url);
        }

        (await kit.SendWithIfMatchAsync(HttpMethod.Delete, $"/api/v1/events/{id}", null, other.Token, null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kit.TransitionAsync(id, "Cancelled", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kit.TransitionAsync(id, "Cancelled", attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // events.read_any (Approver) can read but not change or cancel.
        var approver = await kit.TokenAsync(EventKit.Approver);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{id}", approver)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.TransitionAsync(id, "Cancelled", approver)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // events.update_any (Admin) can cancel anyone's event.
        (await kit.TransitionAsync(id, "Cancelled", await kit.TokenAsync(EventKit.Admin))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Update_needs_if_match_and_rejects_stale_versions()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var ev = await kit.CreateEventAsync();
        var id = ev["id"]!.GetValue<Guid>();
        var etag = $"\"{ev["version"]!.GetValue<string>()}\"";
        var body = UpdateBody(ev, title: "Renamed");

        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}", body, token, null),
            HttpStatusCode.PreconditionRequired, ProblemTypes.PreconditionRequired);
        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}", body, token, "W/" + etag),
            HttpStatusCode.PreconditionFailed, ProblemTypes.PreconditionFailed);

        var ok = await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}", body, token, etag);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        ok.Headers.ETag!.Tag.Should().NotBe(etag);

        // The old ETag is stale now.
        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}", UpdateBody(ev, title: "Again"), token, etag),
            HttpStatusCode.PreconditionFailed, ProblemTypes.PreconditionFailed);
    }

    [Fact]
    public async Task Editable_fields_depend_on_the_status()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var (id, _) = await kit.PublishedEventAsync();
        var current = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{id}", token));
        var etag = $"\"{current["version"]!.GetValue<string>()}\"";

        var rename = await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}", UpdateBody(current, title: "New title"), token, etag);
        await EventKit.ShouldBeProblemAsync(rename, HttpStatusCode.Conflict, ProblemTypes.NotEditable);

        var describe = await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{id}",
            UpdateBody(current, description: "Now with more jazz", visibility: "Private"), token, etag);
        describe.StatusCode.Should().Be(HttpStatusCode.OK, await describe.Content.ReadAsStringAsync());

        var cancelled = await EventInStatusAsync(EventStatus.Cancelled);
        current = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{cancelled}", token));
        var none = await kit.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{cancelled}",
            UpdateBody(current, description: "x"), token, $"\"{current["version"]!.GetValue<string>()}\"");
        await EventKit.ShouldBeProblemAsync(none, HttpStatusCode.Conflict, ProblemTypes.NotEditable);
    }

    [Fact]
    public async Task Only_drafts_can_be_deleted_and_deleted_events_disappear()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var draft = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        (await kit.SendWithIfMatchAsync(HttpMethod.Delete, $"/api/v1/events/{draft}", null, token, null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{draft}", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var (published, _) = await kit.PublishedEventAsync();
        await EventKit.ShouldBeProblemAsync(await kit.SendWithIfMatchAsync(HttpMethod.Delete, $"/api/v1/events/{published}", null, token, null),
            HttpStatusCode.Conflict, ProblemTypes.NotEditable);
    }

    [Fact]
    public async Task Mine_lists_only_the_callers_events_with_paging_filter_and_sort()
    {
        var other = await kit.NewOrganizerAsync();
        var a = await kit.CreateEventAsync(other.Token, title: "Bravo");
        await kit.CreateEventAsync(other.Token, title: "Alpha");
        await kit.TransitionAsync(a["id"]!.GetValue<Guid>(), "Cancelled", other.Token);

        var page = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/events/mine?sort=title:asc&pageSize=1", other.Token));
        page["totalCount"]!.GetValue<int>().Should().Be(2);
        page["totalPages"]!.GetValue<int>().Should().Be(2);
        page["items"]![0]!["title"]!.GetValue<string>().Should().Be("Alpha");

        var cancelled = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/events/mine?status=Cancelled", other.Token));
        cancelled["items"]!.AsArray().Should().ContainSingle();

        (await AuthApi.GetAsync(kit.Client, "/api/v1/events/mine?sort=password", other.Token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/events/mine?pageSize=101", other.Token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/events/mine?page=0", other.Token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Public_listing_shows_only_published_public_events()
    {
        var marker = Guid.NewGuid().ToString("N")[..10];
        var token = await kit.TokenAsync(EventKit.Organizer);
        var draft = await kit.CreateEventAsync(title: $"Draft {marker}");
        var (publicId, _) = await PublishedTitledAsync($"Public {marker}", "Public");
        var (privateId, _) = await PublishedTitledAsync($"Private {marker}", "Private");
        var (cancelledId, _) = await PublishedTitledAsync($"Gone {marker}", "Public");
        await kit.TransitionAsync(cancelledId, "Cancelled", token);

        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}", null));
        list["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().BeEquivalentTo([publicId]);

        // A private published event is reachable by its link only; a draft is not reachable at all.
        var privateSlug = (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{privateId}", token)))["slug"]!.GetValue<string>();
        var bySlug = await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public/{privateSlug}", null);
        bySlug.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = await EventKit.JsonAsync(bySlug);
        detail["ticketTypes"]!.AsArray().Should().ContainSingle();
        detail["ticketTypes"]![0]!["remaining"]!.GetValue<int>().Should().Be(10);
        detail["ticketTypes"]![0]!["price"]!.GetValue<string>().Should().Be("1500.00");
        detail.ToJsonString().Should().NotContain("organizerId").And.NotContain("sold\"");
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public/{draft["slug"]!.GetValue<string>()}", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Public_listing_filters_by_category_and_overlapping_dates()
    {
        var marker = Guid.NewGuid().ToString("N")[..10];
        var (soon, _) = await PublishedTitledAsync($"Soon {marker}", "Public", TimeSpan.FromDays(3));
        var (later, _) = await PublishedTitledAsync($"Later {marker}", "Public", TimeSpan.FromDays(30));

        var from = EventKit.Iso(DateTime.UtcNow.AddDays(20));
        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}&from={from}", null));
        list["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().BeEquivalentTo([later]);

        var to = EventKit.Iso(DateTime.UtcNow.AddDays(10));
        list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}&to={to}", null));
        list["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().BeEquivalentTo([soon]);

        list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}&sort=startsAt:desc", null));
        list["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().Equal(later, soon);

        var category = await fixture.Database.WithDbAsync(async db =>
            (await db.EventCategories.FirstAsync(c => c.Id == db.Events.First(e => e.Id == soon).CategoryId)).Slug);
        list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}&category={category}", null));
        list["totalCount"]!.GetValue<int>().Should().Be(2);
        list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/public?q={marker}&category=no-such-category", null));
        list["totalCount"]!.GetValue<int>().Should().Be(0);

        (await AuthApi.GetAsync(kit.Client, "/api/v1/events/public?from=2030-01-01T00:00:00", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Categories_are_public_and_only_managers_create_them()
    {
        (await AuthApi.GetAsync(kit.Client, "/api/v1/event-categories", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var name = $"Category {Guid.NewGuid():N}"[..25];
        (await AuthApi.PostAsync(kit.Client, "/api/v1/event-categories", new { name }, await kit.TokenAsync(EventKit.Organizer)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = await kit.TokenAsync(EventKit.Admin);
        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/event-categories", new { name, isActive = false }, admin);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(kit.Client, "/api/v1/event-categories", new { name }, admin),
            HttpStatusCode.Conflict, ProblemTypes.DuplicateName);

        var id = (await EventKit.JsonAsync(created))["id"]!.GetValue<Guid>();
        var publicList = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/event-categories?includeInactive=true", null));
        publicList.AsArray().Select(c => c!["id"]!.GetValue<Guid>()).Should().NotContain(id);
        var adminList = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/event-categories?includeInactive=true", admin));
        adminList.AsArray().Select(c => c!["id"]!.GetValue<Guid>()).Should().Contain(id);

        var update = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/event-categories/{id}", new { name, isActive = true }, admin);
        update.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<(Guid, Guid)> PublishedTitledAsync(string title, string visibility, TimeSpan? startsIn = null)
    {
        var ev = await kit.CreateEventAsync(title: title, visibility: visibility, startsIn: startsIn);
        var id = ev["id"]!.GetValue<Guid>();
        var tt = await kit.AddTicketTypeAsync(id);
        await kit.MoveInternallyAsync(id, EventStatus.Scheduled);
        (await kit.TransitionAsync(id, "Published", await kit.TokenAsync(EventKit.Organizer))).EnsureSuccessStatusCode();
        return (id, tt["id"]!.GetValue<Guid>());
    }

    /// <summary>An organizer-owned event in <paramref name="status"/>, reached through real transitions.</summary>
    private async Task<Guid> EventInStatusAsync(EventStatus status, bool withTicketType = true)
    {
        var id = (await kit.CreateEventAsync())["id"]!.GetValue<Guid>();
        if (withTicketType)
        {
            await kit.AddTicketTypeAsync(id);
        }

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var changer = scope.ServiceProvider.GetRequiredService<EventStatusChanger>();
        foreach (var to in PathTo(status))
        {
            var current = await fixture.Database.WithDbAsync(async db => (await db.Events.FindAsync(id))!.Status);
            var transition = EventStateMachine.Find(current, to)!;
            var actor = transition.Actors.HasFlag(TransitionActor.System) ? TransitionActor.System : TransitionActor.Admin;
            await changer.ChangeAsync(id, to, actor, reason: null);
        }

        return id;
    }

    private static EventStatus[] PathTo(EventStatus status) => status switch
    {
        EventStatus.Draft => [],
        EventStatus.Submitted => [EventStatus.Submitted],
        EventStatus.Planning => [EventStatus.Submitted, EventStatus.Planning],
        EventStatus.PlanningFailed => [EventStatus.Submitted, EventStatus.Planning, EventStatus.PlanningFailed],
        EventStatus.ProposalReady => [EventStatus.Submitted, EventStatus.Planning, EventStatus.ProposalReady],
        EventStatus.UnderReview => [.. PathTo(EventStatus.ProposalReady), EventStatus.UnderReview],
        EventStatus.ChangesRequested => [.. PathTo(EventStatus.UnderReview), EventStatus.ChangesRequested],
        EventStatus.Rejected => [.. PathTo(EventStatus.UnderReview), EventStatus.Rejected],
        EventStatus.Approved => [.. PathTo(EventStatus.UnderReview), EventStatus.Approved],
        EventStatus.Scheduled => [.. PathTo(EventStatus.Approved), EventStatus.Scheduled],
        EventStatus.Published => [.. PathTo(EventStatus.Scheduled), EventStatus.Published],
        EventStatus.Cancelled => [EventStatus.Cancelled],
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not reachable from Draft in a test."),
    };

    private static object UpdateBody(System.Text.Json.Nodes.JsonNode ev, string? title = null, string? description = null, string? visibility = null) => new
    {
        title = title ?? ev["title"]!.GetValue<string>(),
        description = description ?? ev["description"]?.GetValue<string>(),
        categoryId = ev["category"]!["id"]!.GetValue<Guid>(),
        timeZone = ev["timeZone"]!.GetValue<string>(),
        expectedAttendance = ev["expectedAttendance"]!.GetValue<int>(),
        visibility = visibility ?? ev["visibility"]!.GetValue<string>(),
        startsAt = ev["startsAt"]?.GetValue<string>(),
        endsAt = ev["endsAt"]?.GetValue<string>(),
    };
}
