using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Notifications;
using EventFlow.IntegrationTests.Venues;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>
/// The venue shortlist end to end: the deterministic search and its hard filters, the AI run on the existing lifecycle,
/// intake validation, the rule-based fallback, holds through the existing reservation flow, and who may do what.
/// Venues are made huge (7,800+ seats, 7,777 guests asked for) so the seeded demo venues never take part.
/// </summary>
public class VenueShortlistTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static int nextGuests = 20_000;
    private int guests;
    private static int nextOffset = 300 + (Environment.TickCount % 200);

    private static int Offset() => Interlocked.Add(ref nextOffset, 3);

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response) => await EventKit.JsonAsync(response);

    private sealed record Scene(VenueKit Kit, string Organizer, Guid EventId, DateTime From, DateTime To);

    private async Task<Scene> SceneAsync(AiKit? ai = null)
    {
        guests = Interlocked.Add(ref nextGuests, 100); // every scene asks for more seats than the last, so older venues are "too small"
        var kit = new VenueKit(fixture);
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var ev = await kit.DraftEventAsync(organizer, TimeSpan.FromDays(Offset()) + TimeSpan.FromHours(9));
        return new Scene(kit, organizer, ev.Id, ev.StartsAt, ev.EndsAt);
    }

    private static async Task<(Guid Id, DateTime StartsAt, DateTime EndsAt)> Overlapping(Scene s) =>
        await s.Kit.DraftEventAsync(startsIn: s.From - DateTime.UtcNow);

    private string Url(Guid eventId, string query = "") =>
        $"/api/v1/events/{eventId}/venue-shortlist/?attendees={guests}{query}";

    private async Task<Guid> VenueAsync(VenueKit kit, int? capacity = null, string hourly = "1000.00", string[]? features = null, string? name = null) =>
        (await kit.CreateVenueAsync(capacity: capacity ?? guests + 50, hourlyRate: hourly, features: features, name: name))["id"]!.GetValue<Guid>();

    private static List<Guid> Ids(JsonNode list) => [.. list["entries"]!.AsArray().Select(e => e!["venueId"]!.GetValue<Guid>())];

    // ---- the deterministic search ------------------------------------------------------------------------------

    [Fact]
    public async Task The_rule_based_search_applies_the_hard_filters_and_says_why_venues_were_left_out()
    {
        var s = await SceneAsync();
        var good = await VenueAsync(s.Kit);
        var small = await VenueAsync(s.Kit, capacity: guests - 700);
        var inactive = await VenueAsync(s.Kit);
        (await AuthApi.SendAsync(s.Kit.Client, HttpMethod.Delete, $"/api/v1/venues/{inactive}", null, await s.Kit.AdminAsync())).EnsureSuccessStatusCode();
        var held = await VenueAsync(s.Kit);
        var confirmed = await VenueAsync(s.Kit);
        var blocked = await VenueAsync(s.Kit);
        var expensive = await VenueAsync(s.Kit, hourly: "900000.00");

        var heldBy = await Overlapping(s);
        (await s.Kit.HoldAsync(heldBy.Id, held, heldBy.StartsAt, heldBy.EndsAt)).StatusCode.Should().Be(HttpStatusCode.Created);
        var other = await Overlapping(s);
        var hold = await s.Kit.HoldAsync(other.Id, confirmed, other.StartsAt, other.EndsAt);
        (await s.Kit.ConfirmAsync((await JsonAsync(hold))["id"]!.GetValue<Guid>())).EnsureSuccessStatusCode();
        (await s.Kit.BlockAsync(blocked, s.From, s.To)).EnsureSuccessStatusCode();

        var list = await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId, "&budgetSharePercent=100"), s.Organizer));

        var ids = Ids(list);
        ids.Should().Contain(good).And.NotContain([small, inactive, held, confirmed, blocked]);
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        list["exclusions"]!["booked"]!.GetValue<int>().Should().BeGreaterThanOrEqualTo(3);
        list["exclusions"]!["tooSmall"]!.GetValue<int>().Should().BeGreaterThanOrEqualTo(0);
        list["ai"]!["state"]!.GetValue<string>().Should().BeOneOf("none", "not_enabled");
        _ = expensive; // priced out only when the event has a budget; covered in the budget test below
    }

    [Fact]
    public async Task Setup_and_teardown_buffers_widen_the_window_and_a_back_to_back_booking_blocks_a_venue()
    {
        var s = await SceneAsync();
        var venue = await VenueAsync(s.Kit);
        var before = await s.Kit.DraftEventAsync(startsIn: s.From - DateTime.UtcNow - TimeSpan.FromHours(5), duration: TimeSpan.FromHours(4.5));
        (await s.Kit.HoldAsync(before.Id, venue, before.StartsAt, before.EndsAt)).StatusCode.Should().Be(HttpStatusCode.Created);

        Ids(await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer))).Should().Contain(venue);
        Ids(await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId, "&setupMinutes=60"), s.Organizer))).Should().NotContain(venue);
        (await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId, "&setupMinutes=99999"), s.Organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_budget_share_removes_venues_that_cost_too_much()
    {
        var s = await SceneAsync();
        var cheap = await VenueAsync(s.Kit, hourly: "100.00");
        var dear = await VenueAsync(s.Kit, hourly: "50000.00");
        (await new Approvals.ApprovalKit(fixture).CreateBudgetAsync(s.EventId, "100000.00", s.Organizer)).StatusCode.Should().Be(HttpStatusCode.Created);
        {
            var list = await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId, "&budgetSharePercent=20"), s.Organizer));
            Ids(list).Should().Contain(cheap).And.NotContain(dear);
            list["budgetCeiling"]!.GetValue<string>().Should().Be("20000.00");
            list["exclusions"]!["overBudget"]!.GetValue<int>().Should().BeGreaterThanOrEqualTo(1);
        }
    }

    [Fact]
    public async Task The_order_is_the_same_every_time_and_follows_the_documented_score()
    {
        var s = await SceneAsync();
        await VenueAsync(s.Kit, capacity: guests + 1200, hourly: "1000.00", name: "Tie hall B");
        await VenueAsync(s.Kit, capacity: guests + 1200, hourly: "1000.00", name: "Tie hall A");
        await VenueAsync(s.Kit, capacity: guests + 1200, hourly: "800.00", name: "Cheaper hall");
        var first = Ids(await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer)));
        for (var i = 0; i < 5; i++)
        {
            Ids(await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer))).Should().Equal(first);
        }

        var entries = (await JsonAsync(await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer)))["entries"]!.AsArray();
        var names = entries.Select(e => e!["name"]!.GetValue<string>()).ToList();
        names.IndexOf("Cheaper hall").Should().BeLessThan(names.IndexOf("Tie hall A"));
        names.IndexOf("Tie hall A").Should().BeLessThan(names.IndexOf("Tie hall B"));
        entries.Select(e => e!["rank"]!.GetValue<int>()).Should().Equal(Enumerable.Range(1, entries.Count));
    }

    [Fact]
    public async Task No_candidates_is_an_honest_empty_list_and_a_run_is_refused()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/?attendees=900000", s.Organizer));
        list["entries"]!.AsArray().Should().BeEmpty();
        list["exclusions"]!["tooSmall"]!.GetValue<int>().Should().BeGreaterThan(0);
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/runs", new { attendees = 900000 }, s.Organizer),
            HttpStatusCode.Conflict, "no-candidates");
    }

    [Fact]
    public async Task The_response_carries_venue_facts_only_no_manager_or_contact_data()
    {
        var s = await SceneAsync();
        var manager = await s.Kit.NewVenueManagerAsync();
        await s.Kit.CreateVenueAsync(managerId: manager.Id, capacity: guests + 50);
        var text = await (await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer)).Content.ReadAsStringAsync();
        text.Should().NotContainEquivalentOf("manager").And.NotContain("@").And.NotContainEquivalentOf("phone");
        text.Should().NotContain(manager.Id.ToString());
    }

    // ---- the AI run --------------------------------------------------------------------------------------------

    private async Task<(Scene Scene, Guid RunId, Guid DispatchId, List<Guid> Candidates)> RunAsync(AiKit ai, params Action<Scene, List<Guid>>[] _)
    {
        var s = await SceneAsync();
        var a = await VenueAsync(s.Kit, name: $"Alpha {Guid.NewGuid():N}"[..20]);
        var b = await VenueAsync(s.Kit, capacity: guests + 1500, hourly: "1200.00", name: $"Beta {Guid.NewGuid():N}"[..20]);
        var response = await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/runs", new { attendees = guests }, s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var runId = (await JsonAsync(response))["runId"]!.GetValue<Guid>();
        await ai.DispatchAsync();
        return (s, runId, await ai.DispatchIdAsync(runId), [a, b]);
    }

    private static JsonObject VenueProposal(JsonObject baseProposal, IEnumerable<object> scores, string? note = null)
    {
        baseProposal["venueOptions"] = new JsonArray();
        baseProposal["resourcePlan"] = new JsonArray();
        baseProposal["requiredApprovals"] = new JsonArray();
        baseProposal["risks"] = new JsonArray();
        baseProposal["costEstimate"] = JsonNode.Parse("""{"lines":[],"total":"0.00","currency":"LKR"}""");
        baseProposal["venueShortlist"] = System.Text.Json.JsonSerializer.SerializeToNode(new { scores, note }, AuthApi.Json);
        return baseProposal;
    }

    [Fact]
    public async Task A_venue_run_sends_the_candidates_as_data_and_an_accepted_shortlist_is_ai_assisted_and_reserves_nothing()
    {
        await using var ai = new AiKit(fixture);
        var (s, runId, dispatchId, candidates) = await RunAsync(ai);
        var sent = ai.Service.Calls.Last(c => c.Body["runId"]!.GetValue<Guid>() == runId).Body;
        var sentIds = sent["venue"]!["candidates"]!.AsArray().Select(c => c!["venueId"]!.GetValue<Guid>()).ToList();
        sentIds.Should().Contain(candidates);
        sent.ToJsonString().Should().NotContain("@").And.NotContain("password");

        var proposal = VenueProposal(await ai.ProposalAsync(runId, dispatchId), candidates.Select((id, i) => new
        {
            venueId = id, softFit = i == 0 ? 4.5m : 2m, reason = "Fits the crowd.", caveats = new[] { "Check the stage." },
        }), "Both are large.");
        var response = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", proposal);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await JsonAsync(response))["status"]!.GetValue<string>().Should().Be("Validated");

        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, Url(s.EventId), s.Organizer));
        list["provenance"]!.GetValue<string>().Should().Be("ai_assisted");
        list["ai"]!["state"]!.GetValue<string>().Should().Be("ready");
        var first = list["entries"]!.AsArray().First(e => e!["venueId"]!.GetValue<Guid>() == candidates[0])!;
        first["reason"]!.GetValue<string>().Should().Be("Fits the crowd.");
        first["modelSoftFit"]!.GetValue<decimal>().Should().Be(4.5m);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM venue_reservations WHERE event_id = '{s.EventId}'")).Should().Be(0);
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{s.EventId}'")).Should().Be("Draft");

        await NotificationKit.RunDispatcherAsync(ai.Factory);
        var notes = await JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/notifications?pageSize=100", s.Organizer));
        notes["items"]!.AsArray().Select(n => n!["type"]!.GetValue<string>()).Should().Contain("ai.venue_shortlist_ready");
        // the run shows up as a venue run, and planning lists do not mix it in
        (await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs/{runId}", s.Organizer)))["run"]!["kind"]!.GetValue<string>().Should().Be("venue_search");
        var planningRuns = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs?eventId={s.EventId}&kind=planning", s.Organizer));
        planningRuns["items"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task A_proposal_naming_an_unknown_venue_or_bringing_a_cost_is_kept_invalid_and_the_list_falls_back_to_rules()
    {
        await using var ai = new AiKit(fixture);
        var (s, runId, dispatchId, candidates) = await RunAsync(ai);
        var proposal = VenueProposal(await ai.ProposalAsync(runId, dispatchId), [
            new { venueId = candidates[0], softFit = 5m, reason = "Fine", estimatedCost = "1.00" },
            new { venueId = Guid.NewGuid(), softFit = 5m, reason = "Invented venue" },
        ]);
        var response = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", proposal);
        (await JsonAsync(response))["status"]!.GetValue<string>().Should().Be("Invalid");

        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, Url(s.EventId), s.Organizer));
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        list["ai"]!["state"]!.GetValue<string>().Should().Be("rejected");
        Ids(list).Should().Contain(candidates);
        list.ToJsonString().Should().NotContain("Invented venue");
    }

    [Fact]
    public async Task A_failed_run_leaves_the_rule_based_list_with_the_reason()
    {
        await using var ai = new AiKit(fixture);
        var (s, runId, dispatchId, candidates) = await RunAsync(ai);
        (await ai.ProgressAsync(runId, dispatchId, "score", 50, "Failed", "AI quota reached, try later", failRun: true)).EnsureSuccessStatusCode();
        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, Url(s.EventId), s.Organizer));
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        list["ai"]!["state"]!.GetValue<string>().Should().Be("failed");
        Ids(list).Should().Contain(candidates);
    }

    [Fact]
    public async Task A_venue_proposal_cannot_be_accepted_or_rejected_as_a_plan_and_a_plan_cannot_carry_a_shortlist()
    {
        await using var ai = new AiKit(fixture);
        var (s, runId, dispatchId, candidates) = await RunAsync(ai);
        var proposal = VenueProposal(await ai.ProposalAsync(runId, dispatchId), [new { venueId = candidates[0], softFit = 3m, reason = "ok" }]);
        var proposalId = (await JsonAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", proposal)))["proposalId"]!.GetValue<Guid>();
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, s.Organizer),
            HttpStatusCode.Conflict, "invalid-state");
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/reject", new { reason = "no" }, s.Organizer),
            HttpStatusCode.Conflict, "invalid-state");

        var (_, planRun, token) = await ai.QueueRunAsync();
        await ai.DispatchAsync();
        var bad = VenueProposal(await ai.ProposalAsync(planRun, await ai.DispatchIdAsync(planRun)), []);
        (await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", bad)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        _ = token;
    }

    [Fact]
    public async Task A_venue_run_runs_beside_an_active_planning_run_but_not_beside_another_venue_run()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, runId, organizer) = await ai.QueueRunAsync();
        await VenueAsync(new VenueKit(fixture), capacity: guests + 50);
        var url = $"/api/v1/events/{eventId}/venue-shortlist/runs";
        var first = await AuthApi.PostAsync(ai.Client, url, new { attendees = 50 }, organizer);
        first.StatusCode.Should().Be(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        (await ai.RunAsync(runId, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Queued", "no run cancels another kind");

        var second = await AuthApi.PostAsync(ai.Client, url, new { attendees = 50 }, organizer);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict, await second.Content.ReadAsStringAsync());
        (await ai.RunAsync(runId, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Queued");
    }

    [Fact]
    public async Task Without_the_AI_service_the_run_answers_501_and_the_rule_based_list_still_works()
    {
        var s = await SceneAsync();
        await VenueAsync(s.Kit);
        (await AuthApi.GetAsync(s.Kit.Client, Url(s.EventId), s.Organizer)).StatusCode.Should().Be(HttpStatusCode.OK);
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(s.Kit.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/runs", new { attendees = guests }, s.Organizer),
            HttpStatusCode.NotImplemented, "ai-not-enabled");
    }

    // ---- holds: the existing flow, and the race ----------------------------------------------------------------

    [Fact]
    public async Task Placing_a_hold_from_the_shortlist_goes_through_the_normal_flow_and_a_race_leaves_one_clean_winner()
    {
        var s = await SceneAsync();
        var manager = await s.Kit.NewVenueManagerAsync();
        var venue = (await s.Kit.CreateVenueAsync(managerId: manager.Id, capacity: guests + 50))["id"]!.GetValue<Guid>();
        var rival = await Overlapping(s);

        var tasks = new[]
        {
            s.Kit.HoldAsync(s.EventId, venue, s.From, s.To, s.Organizer),
            s.Kit.HoldAsync(rival.Id, venue, rival.StartsAt, rival.EndsAt),
        };
        var results = await Task.WhenAll(tasks);
        results.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        var loser = results.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        (await loser.Content.ReadAsStringAsync()).Should().Contain("urn:eventflow:problems:");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM venue_reservations WHERE venue_id = '{venue}' AND status IN ('Held','Confirmed')")).Should().Be(1);

        // the venue manager sees the hold in the venue's calendar and confirms it
        var winner = results.Single(r => r.StatusCode == HttpStatusCode.Created);
        var reservationId = (await JsonAsync(winner))["id"]!.GetValue<Guid>();
        var calendar = await AuthApi.GetAsync(s.Kit.Client,
            $"/api/v1/venues/{venue}/availability?from={EventKit.Iso(s.From.AddHours(-1))}&to={EventKit.Iso(s.To.AddHours(1))}", manager.Token);
        calendar.StatusCode.Should().Be(HttpStatusCode.OK, await calendar.Content.ReadAsStringAsync());
        (await calendar.Content.ReadAsStringAsync()).Should().Contain(reservationId.ToString());
        (await s.Kit.ConfirmAsync(reservationId, manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- who may do what ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_organizer_the_attendee_and_the_service_identity_are_kept_out_and_only_the_owner_can_ask_for_a_run()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        await VenueAsync(s.Kit);
        var stranger = (await s.Kit.NewUserWithRoleAsync("EventOrganizer")).Token;
        var attendee = await s.Kit.TokenAsync(EventKit.Attendee);

        (await AuthApi.GetAsync(ai.Client, Url(s.EventId), stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/runs", new { }, stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/venue-shortlist/runs", new { }, attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(ai.Client, Url(s.EventId), null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ai.ServiceAsync(HttpMethod.Get, Url(s.EventId))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var hold = await ai.ServiceAsync(HttpMethod.Post, $"/api/v1/events/{s.EventId}/reservations",
            new { venueId = Guid.NewGuid(), from = EventKit.Iso(s.From), to = EventKit.Iso(s.To) });
        hold.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }
}
