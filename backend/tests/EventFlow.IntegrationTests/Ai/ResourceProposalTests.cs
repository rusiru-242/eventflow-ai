using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Notifications;
using EventFlow.IntegrationTests.Resources;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>
/// The equipment list end to end: need lines, the closed catalog and exact-peak availability, the AI run on the existing
/// lifecycle next to other kinds of run, intake validation, the rule-based fallback, per-line allocation requests through
/// the Phase 07 service (including the race), and who may do what. Items carry a unique word so only they match a need.
/// </summary>
public class ResourceProposalTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static int nextOffset = 400 + (Environment.TickCount % 200);

    private readonly ResourceKit res = new(fixture);

    private static int Offset() => Interlocked.Add(ref nextOffset, 3);

    // Letters only, and never ending in "s". Need labels pass through AiText.ForModel, which redacts nine or more digits as a
    // phone number, and the tokenizer singularises a trailing "s". A hex word ("q" + 10 hex characters) held such a digit run in
    // about 3-4 % of draws, so its line key silently became "[phone]" and the need matched nothing (the earlier, rare failure).
    private static string Word() => "q" + string.Concat(Guid.NewGuid().ToByteArray().Take(10).Select(b => (char)('a' + (b % 26)))) + "x";

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response) => await EventKit.JsonAsync(response);

    private sealed record Scene(string Word, string Organizer, Guid EventId, DateTime From, DateTime To);

    private async Task<Scene> SceneAsync(int attendees = 120)
    {
        var organizer = await res.OrganizerAsync();
        var ev = await res.Venues.DraftEventAsync(organizer, TimeSpan.FromDays(Offset()) + TimeSpan.FromHours(9), expectedAttendance: attendees);
        return new Scene(Word(), organizer, ev.Id, ev.StartsAt, ev.EndsAt);
    }

    /// <summary>An item whose name holds the scene's unique word, so a need with that word matches it and nothing else.</summary>
    private async Task<Guid> ItemAsync(string word, int stock, string rate = "500.00", bool serialized = false, bool active = true, string suffix = "unit")
    {
        var category = await res.CategoryAsync();
        var response = await AuthApi.PostAsync(res.Client, "/api/v1/equipment",
            ResourceKit.EquipmentBody(category, name: $"{word} {suffix}", dailyRate: rate, serialized: serialized,
                initialQuantity: serialized ? null : stock, isActive: active), await res.ManagerAsync());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var id = (await JsonAsync(response))["id"]!.GetValue<Guid>();
        if (serialized)
        {
            for (var i = 0; i < stock; i++)
            {
                await res.UnitAsync(id, $"SN-{i:000}");
            }
        }

        return id;
    }

    private static string Url(Scene s, string query = "") => $"/api/v1/events/{s.EventId}/resource-proposal/?need={s.Word}:6{query}";

    private static string RunsUrl(Guid eventId) => $"/api/v1/events/{eventId}/resource-proposal/runs";

    private static string AllocationsUrl(Guid eventId) => $"/api/v1/events/{eventId}/resource-proposal/allocations";

    private async Task<JsonNode> ListAsync(Scene s, string query = "", HttpClient? client = null)
    {
        var response = await AuthApi.GetAsync(client ?? res.Client, Url(s, query), s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await JsonAsync(response);
    }

    private static JsonNode Line(JsonNode list, string key)
    {
        var lines = list["lines"]?.AsArray();
        lines.Should().NotBeNull(list.ToJsonString());
        return lines!.SingleOrDefault(l => l?["needKey"]?.GetValue<string>() == key)
            ?? throw new InvalidOperationException($"No line {key} in {list.ToJsonString()}");
    }

    private static JsonNode First(JsonNode line) => line["items"]!.AsArray()[0]!;

    private Task<HttpResponseMessage> RequestAsync(
        Scene s, Guid eventId, IEnumerable<(string Key, (Guid Id, int Quantity)[] Items)> lines, string? key = null, string? token = null) =>
        res.Events.PostIdempotentAsync(AllocationsUrl(eventId),
            new
            {
                lines = lines.Select(l => new { needKey = l.Key, items = l.Items.Select(i => new { equipmentId = i.Id, quantity = i.Quantity }) }),
                setupMinutes = 0,
                teardownMinutes = 0,
            }, token ?? s.Organizer, key ?? Guid.NewGuid().ToString());

    // ---- the deterministic list -----------------------------------------------------------------------------------

    [Fact]
    public async Task The_rule_based_list_reads_the_exact_peak_ignores_expired_and_released_holds_and_computes_the_cost()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, stock: 10);
        var other = await res.UndatedEventAsync();

        var list = await ListAsync(s);
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        var line = Line(list, s.Word);
        line["baselineQuantity"]!.GetValue<int>().Should().Be(6);
        line["source"]!.GetValue<string>().Should().Be("organizer");
        var entry = First(line);
        (entry["equipmentId"]!.GetValue<Guid>(), entry["quantity"]!.GetValue<int>(), entry["available"]!.GetValue<int>(), entry["shortage"]!.GetValue<int>())
            .Should().Be((item, 6, 10, 0));
        var days = entry["days"]!.GetValue<int>();
        entry["lineCost"]!.GetValue<string>().Should().Be((500m * 6 * days).ToString("F2", CultureInfo.InvariantCulture));
        list["grandTotal"]!.GetValue<string>().Should().Be(entry["lineCost"]!.GetValue<string>());
        list["totalShortage"]!.GetValue<int>().Should().Be(0);

        // Two 5-unit allocations that never overlap: the exact peak is 5, not 10.
        await res.InsertAllocationAsync(item, other, s.From, s.From.AddHours(1), 5);
        await res.InsertAllocationAsync(item, other, s.To.AddHours(-1), s.To, 5);
        await res.InsertAllocationAsync(item, other, s.From, s.To, 9, expired: true);
        await res.InsertAllocationAsync(item, other, s.From, s.To, 9, status: "Released");
        entry = First(Line(await ListAsync(s), s.Word));
        (entry["peakDemand"]!.GetValue<int>(), entry["available"]!.GetValue<int>(), entry["shortage"]!.GetValue<int>()).Should().Be((5, 5, 1));
        entry["availability"]!.GetValue<string>().Should().Be("short");

        // A third one that overlaps both: the peak is 6 in the first hour, so 4 are free.
        await res.InsertAllocationAsync(item, other, s.From, s.To, 1);
        entry = First(Line(await ListAsync(s), s.Word));
        entry["available"]!.GetValue<int>().Should().Be(4);
        Line(await ListAsync(s), s.Word)["status"]!.GetValue<string>().Should().Be("shortage");
    }

    [Fact]
    public async Task A_serialized_item_counts_its_available_units_as_capacity()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, stock: 3, serialized: true);
        var entry = First(Line(await ListAsync(s), s.Word));
        (entry["equipmentId"]!.GetValue<Guid>(), entry["isSerialized"]!.GetValue<bool>(), entry["capacity"]!.GetValue<int>(), entry["available"]!.GetValue<int>(),
            entry["shortage"]!.GetValue<int>()).Should().Be((item, true, 3, 3, 3));
    }

    [Fact]
    public async Task Candidates_are_the_active_matching_items_best_first_and_a_shortfall_spills_to_the_next_item()
    {
        var s = await SceneAsync();
        var dear = await ItemAsync(s.Word, 10, rate: "900.00", suffix: "unit dear");
        var cheap = await ItemAsync(s.Word, 10, rate: "100.00", suffix: "unit cheap");
        var empty = await ItemAsync(s.Word, 0, rate: "50.00", suffix: "unit empty");
        var inactive = await ItemAsync(s.Word, 10, active: false, suffix: "unit retired");

        var line = Line(await ListAsync(s), s.Word);
        // Six of a need that has 10 free in each of two items: the cheaper, in-stock item takes all six.
        line["items"]!.AsArray().Select(i => i!["equipmentId"]!.GetValue<Guid>()).Should().Equal(cheap);
        var others = line["alternatives"]!.AsArray().Select(a => a!["equipmentId"]!.GetValue<Guid>()).ToList();
        others.Should().Equal(dear, empty);
        others.Should().NotContain(inactive);

        // Fourteen of it: ten from the cheap one, the rest from the next.
        var big = await JsonAsync(await AuthApi.GetAsync(res.Client, $"/api/v1/events/{s.EventId}/resource-proposal/?need={s.Word}:14", s.Organizer));
        var items = Line(big, s.Word)["items"]!.AsArray();
        items.Select(i => (i!["equipmentId"]!.GetValue<Guid>(), i["quantity"]!.GetValue<int>())).Should().Equal((cheap, 10), (dear, 4));
        Line(big, s.Word)["shortage"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task A_need_with_no_match_is_an_empty_line_and_a_run_for_it_is_refused()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var line = Line(await ListAsync(s), s.Word);
        line["status"]!.GetValue<string>().Should().Be("no_candidates");
        line["items"]!.AsArray().Should().BeEmpty();
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { needs = new[] { new { category = s.Word, quantity = 3 } } }, s.Organizer),
            HttpStatusCode.Conflict, "no-candidates");
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { }, s.Organizer),
            HttpStatusCode.Conflict, "no-candidates");
    }

    [Fact]
    public async Task Baselines_follow_the_attendees_for_known_needs_and_the_band_is_reported()
    {
        var s = await SceneAsync(attendees: 250);
        var list = await JsonAsync(await AuthApi.GetAsync(res.Client, $"/api/v1/events/{s.EventId}/resource-proposal/?need=Chairs&need=Round%20tables:7", s.Organizer));
        var chairs = Line(list, "chair");
        (chairs["baselineQuantity"]!.GetValue<int>(), chairs["band"]!["min"]!.GetValue<int>(), chairs["band"]!["max"]!.GetValue<int>()).Should().Be((250, 187, 313));
        Line(list, "round-table")["baselineQuantity"]!.GetValue<int>().Should().Be(7, "a typed quantity wins over the ratio");
    }

    [Fact]
    public async Task Bad_filters_and_dates_are_refused_with_a_clear_answer()
    {
        var s = await SceneAsync();
        (await AuthApi.GetAsync(res.Client, Url(s, "&setupMinutes=99999"), s.Organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(res.Client, Url(s, "&attendees=0"), s.Organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(res.Client, Url(s, "&source=nonsense"), s.Organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var undated = (await res.Venues.DraftEventAsync(s.Organizer, withDates: false)).Id;
        await EventKit.ShouldBeProblemAsync(await AuthApi.GetAsync(res.Client, $"/api/v1/events/{undated}/resource-proposal/", s.Organizer),
            HttpStatusCode.Conflict, "invalid-state");
    }

    [Fact]
    public async Task A_need_that_looks_like_a_phone_number_is_redacted_before_it_becomes_a_line()
    {
        // The cause of the earlier rare failure, pinned: nine or more digits are redacted like a phone number.
        var s = await SceneAsync();
        var response = await AuthApi.GetAsync(res.Client, $"/api/v1/events/{s.EventId}/resource-proposal/?need=q1234567890:3", s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var keys = (await JsonAsync(response))["lines"]!.AsArray().Select(l => l!["needKey"]!.GetValue<string>()).ToList();
        keys.Should().NotContain(k => k.Contains("1234567890", StringComparison.Ordinal));
        keys.Should().Contain("q-phone");
    }

    [Fact]
    public async Task Needs_come_from_the_newest_plan_and_the_planning_request()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, _, _, organizer, _) = await ai.SubmitPlanAsync();
        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/events/{eventId}/resource-proposal/", organizer));
        var mic = Line(list, "microphone");
        (mic["source"]!.GetValue<string>(), mic["baselineQuantity"]!.GetValue<int>()).Should().Be(("plan", 4));
    }

    // ---- the AI run ----------------------------------------------------------------------------------------------

    private async Task<(Scene Scene, Guid Item, Guid Alt, Guid RunId, Guid DispatchId)> RunAsync(AiKit ai)
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10, suffix: "unit a");
        var alt = await ItemAsync(s.Word, 20, rate: "800.00", suffix: "unit b");
        var response = await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { needs = new[] { new { category = s.Word, quantity = 6 } } }, s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var runId = (await JsonAsync(response))["runId"]!.GetValue<Guid>();
        await ai.DispatchAsync();
        return (s, item, alt, runId, await ai.DispatchIdAsync(runId));
    }

    private static JsonObject ResourceBody(JsonObject baseProposal, object lines, string? note = null)
    {
        baseProposal["venueOptions"] = new JsonArray();
        baseProposal["resourcePlan"] = new JsonArray();
        baseProposal["requiredApprovals"] = new JsonArray();
        baseProposal["risks"] = new JsonArray();
        baseProposal["costEstimate"] = JsonNode.Parse("""{"lines":[],"total":"0.00","currency":"LKR"}""");
        baseProposal["resourceProposal"] = System.Text.Json.JsonSerializer.SerializeToNode(new { lines, note }, AuthApi.Json);
        return baseProposal;
    }

    [Fact]
    public async Task A_resource_run_sends_the_need_lines_as_data_and_an_accepted_list_is_ai_assisted_and_holds_nothing()
    {
        await using var ai = new AiKit(fixture);
        var (s, item, alt, runId, dispatchId) = await RunAsync(ai);
        var sent = ai.Service.Calls.Last(c => c.Body["runId"]!.GetValue<Guid>() == runId).Body;
        var need = sent["resource"]!["needs"]!.AsArray().Single()!;
        need["key"]!.GetValue<string>().Should().Be(s.Word);
        need["candidates"]!.AsArray().Select(c => c!["equipmentId"]!.GetValue<Guid>()).Should().BeEquivalentTo([item, alt]);
        sent["venue"].Should().BeNull();
        sent.ToJsonString().Should().NotContain("@").And.NotContain("password");

        var body = ResourceBody(await ai.ProposalAsync(runId, dispatchId), new[]
        {
            new
            {
                needKey = s.Word,
                choices = new[] { new { equipmentId = alt, quantity = 6, reason = "More free.", caveats = new[] { "Check the load-in." }, substitutionNote = "Dearer but plentiful." } },
                note = "Two options.",
            },
        }, "Looks fine.");
        var response = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await JsonAsync(response))["status"]!.GetValue<string>().Should().Be("Validated");

        var list = await ListAsync(s, client: ai.Client);
        list["provenance"]!.GetValue<string>().Should().Be("ai_assisted");
        list["ai"]!["state"]!.GetValue<string>().Should().Be("ready");
        var entry = First(Line(list, s.Word));
        (entry["equipmentId"]!.GetValue<Guid>(), entry["reason"]!.GetValue<string>(), entry["substitutionNote"]!.GetValue<string>())
            .Should().Be((alt, "More free.", "Dearer but plentiful."));
        entry["lineCost"]!.GetValue<string>().Should().Be((800m * 6 * entry["days"]!.GetValue<int>()).ToString("F2", CultureInfo.InvariantCulture), "the backend computes the cost");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(0);
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{s.EventId}'")).Should().Be("Draft");

        await NotificationKit.RunDispatcherAsync(ai.Factory);
        var notes = await JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/notifications?pageSize=100", s.Organizer));
        notes["items"]!.AsArray().Select(n => n!["type"]!.GetValue<string>()).Should().Contain("ai.resource_proposal_ready");
        (await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs/{runId}", s.Organizer)))["run"]!["kind"]!.GetValue<string>().Should().Be("resource_search");
        (await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs?eventId={s.EventId}&kind=planning", s.Organizer)))["items"]!.AsArray().Should().BeEmpty();
        (await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs?eventId={s.EventId}&kind=resource_search", s.Organizer)))["items"]!.AsArray().Should().HaveCount(1);
    }

    [Fact]
    public async Task An_out_of_band_quantity_is_clamped_availability_is_read_again_and_a_new_shortage_marks_the_list_stale()
    {
        await using var ai = new AiKit(fixture);
        var (s, item, _, runId, dispatchId) = await RunAsync(ai);
        var body = ResourceBody(await ai.ProposalAsync(runId, dispatchId), new[]
        {
            new { needKey = s.Word, choices = new[] { new { equipmentId = item, quantity = 9, reason = "Take them all." } } },
        });
        (await JsonAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body)))["status"]!.GetValue<string>().Should().Be("Validated");

        var list = await ListAsync(s, client: ai.Client);
        First(Line(list, s.Word))["quantity"]!.GetValue<int>().Should().Be(8, "the band around 6 is 4 to 8");
        list["stale"]!.GetValue<bool>().Should().BeFalse();

        await res.InsertAllocationAsync(item, await res.UndatedEventAsync(), s.From, s.To, 5);
        list = await ListAsync(s, client: ai.Client);
        var entry = First(Line(list, s.Word));
        (entry["available"]!.GetValue<int>(), entry["shortage"]!.GetValue<int>()).Should().Be((5, 3));
        list["stale"]!.GetValue<bool>().Should().BeTrue();
        list["provenance"]!.GetValue<string>().Should().Be("ai_assisted");
    }

    [Fact]
    public async Task A_proposal_with_an_unknown_item_or_a_cost_is_kept_invalid_and_the_list_falls_back_to_rules()
    {
        await using var ai = new AiKit(fixture);
        var (s, item, alt, runId, dispatchId) = await RunAsync(ai);
        var body = ResourceBody(await ai.ProposalAsync(runId, dispatchId), new[]
        {
            new
            {
                needKey = s.Word,
                choices = new object[]
                {
                    new { equipmentId = item, quantity = 3, reason = "Fine", estimatedCost = "1.00" },
                    new { equipmentId = Guid.NewGuid(), quantity = 3, reason = "Invented item" },
                },
            },
        });
        (await JsonAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body)))["status"]!.GetValue<string>().Should().Be("Invalid");

        var list = await ListAsync(s, client: ai.Client);
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        list["ai"]!["state"]!.GetValue<string>().Should().Be("rejected");
        var line = Line(list, s.Word);
        var ids = line["items"]!.AsArray().Select(i => i!["equipmentId"]!.GetValue<Guid>())
            .Concat(line["alternatives"]!.AsArray().Select(i => i!["equipmentId"]!.GetValue<Guid>())).ToList();
        ids.Should().BeEquivalentTo([item, alt]);
        list.ToJsonString().Should().NotContain("Invented item");
    }

    [Fact]
    public async Task A_failed_run_leaves_the_rule_based_list_with_the_reason_and_nothing_held()
    {
        await using var ai = new AiKit(fixture);
        var (s, _, _, runId, dispatchId) = await RunAsync(ai);
        (await ai.ProgressAsync(runId, dispatchId, "suggest_equipment", 50, "Failed", "AI quota reached, try later", failRun: true)).EnsureSuccessStatusCode();
        var list = await ListAsync(s, client: ai.Client);
        list["provenance"]!.GetValue<string>().Should().Be("rule_based");
        (list["ai"]!["state"]!.GetValue<string>(), list["ai"]!["message"]!.GetValue<string>()).Should().Be(("failed", "AI quota reached, try later"));
        Line(list, s.Word)["items"]!.AsArray().Should().NotBeEmpty();
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(0);
    }

    [Fact]
    public async Task A_resource_proposal_cannot_be_accepted_as_a_plan_and_only_a_resource_run_may_carry_one()
    {
        await using var ai = new AiKit(fixture);
        var (s, item, _, runId, dispatchId) = await RunAsync(ai);
        var body = ResourceBody(await ai.ProposalAsync(runId, dispatchId),
            new[] { new { needKey = s.Word, choices = new[] { new { equipmentId = item, quantity = 6, reason = "ok" } } } });
        var proposalId = (await JsonAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body)))["proposalId"]!.GetValue<Guid>();
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, s.Organizer),
            HttpStatusCode.Conflict, "invalid-state");

        var (_, planRun, _) = await ai.QueueRunAsync();
        await ai.DispatchAsync();
        var bad = ResourceBody(await ai.ProposalAsync(planRun, await ai.DispatchIdAsync(planRun)), Array.Empty<object>());
        (await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", bad)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Runs_of_different_kinds_are_active_together_but_two_of_one_kind_are_not_and_no_run_cancels_another()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, planningRun, organizer) = await ai.QueueRunAsync();
        var word = Word();
        await ItemAsync(word, 10);
        var body = new { needs = new[] { new { category = word, quantity = 3 } } };

        var first = await AuthApi.PostAsync(ai.Client, RunsUrl(eventId), body, organizer);
        first.StatusCode.Should().Be(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        (await ai.RunAsync(planningRun, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Queued", "a resource run does not cancel the plan");

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, RunsUrl(eventId), body, organizer), HttpStatusCode.Conflict, "invalid-state");
        (await ai.RunAsync(planningRun, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Queued");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM ai_workflows WHERE event_id = '{eventId}' AND status IN ('Queued','Running')")).Should().Be(2);

        // A new planning request still cancels only the planning run.
        await ai.RequestPlanningAsync(eventId, organizer);
        (await ai.RunAsync(planningRun, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Cancelled");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM ai_workflows WHERE event_id = '{eventId}' AND kind = 'resource_search' AND status = 'Queued'")).Should().Be(1);
    }

    // ---- holds: the existing flow, per line, and the race --------------------------------------------------------

    [Fact]
    public async Task Requesting_an_allocation_holds_through_the_normal_flow_per_line_and_a_manager_confirms_it()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10);
        var response = await RequestAsync(s, s.EventId, [(s.Word, [(item, 4)])]);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var result = await JsonAsync(response);
        (result["held"]!.GetValue<int>(), result["notHeld"]!.GetValue<int>()).Should().Be((1, 0));
        var line = result["lines"]!.AsArray().Single()!;
        line["outcome"]!.GetValue<string>().Should().Be("held");
        var hold = line["holds"]!.AsArray().Single()!;
        hold["quantity"]!.GetValue<int>().Should().Be(4);
        hold["holdExpiresAt"]!.GetValue<DateTime>().Should().BeAfter(DateTime.UtcNow.AddHours(70));
        var allocationId = hold["allocationId"]!.GetValue<Guid>();
        (await res.StatusAsync(allocationId)).Should().Be("Held", "nothing is confirmed by asking");

        var entry = First(Line(await ListAsync(s), s.Word));
        (entry["heldByEvent"]!.GetValue<int>(), entry["available"]!.GetValue<int>()).Should().Be((4, 6));

        (await res.ConfirmAsync(allocationId)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.StatusAsync(allocationId)).Should().Be("Confirmed");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'ai.resource_allocation_requested' AND entity_id = '{s.EventId}'")).Should().Be(1);
    }

    [Fact]
    public async Task A_repeated_request_with_the_same_key_holds_once()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10);
        var key = Guid.NewGuid().ToString();
        var one = await RequestAsync(s, s.EventId, [(s.Word, [(item, 3)])], key);
        var two = await RequestAsync(s, s.EventId, [(s.Word, [(item, 3)])], key);
        one.StatusCode.Should().Be(HttpStatusCode.OK);
        two.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(1);
        (await res.Events.PostIdempotentAsync(AllocationsUrl(s.EventId), new { lines = Array.Empty<object>() }, s.Organizer, null)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest, "the Idempotency-Key is required");
    }

    [Fact]
    public async Task Each_line_has_its_own_outcome_a_short_line_changes_nothing_and_the_others_still_hold()
    {
        var s = await SceneAsync();
        var plenty = await ItemAsync(s.Word, 10);
        var wordB = Word();
        var scarce = await ItemAsync(wordB, 2);
        var wrong = await ItemAsync(Word(), 10);

        var response = await RequestAsync(s, s.EventId, [(s.Word, [(plenty, 3)]), (wordB, [(scarce, 5)]), (s.Word + "x", [(wrong, 1)])]);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var result = await JsonAsync(response);
        var outcomes = result["lines"]!.AsArray().ToDictionary(l => l!["needKey"]!.GetValue<string>(), l => l!);
        outcomes[s.Word]["outcome"]!.GetValue<string>().Should().Be("held");
        outcomes[wordB]["outcome"]!.GetValue<string>().Should().Be("shortage");
        outcomes[wordB]["problem"]!.GetValue<string>().Should().Contain("insufficient-stock");
        outcomes[s.Word + "x"]["outcome"]!.GetValue<string>().Should().Be("refused", "an item that does not match the need is refused");
        (result["held"]!.GetValue<int>(), result["notHeld"]!.GetValue<int>()).Should().Be((1, 2));
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(1);
    }

    [Fact]
    public async Task Two_events_asking_for_the_last_units_at_once_leave_one_clean_winner_and_a_clean_loser()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 6);
        var rival = await res.Venues.DraftEventAsync(s.Organizer, s.From - DateTime.UtcNow);
        var results = await Task.WhenAll(
            RequestAsync(s, s.EventId, [(s.Word, [(item, 6)])]),
            RequestAsync(s, rival.Id, [(s.Word, [(item, 6)])]));

        results.Select(r => r.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        var lines = (await Task.WhenAll(results.Select(JsonAsync))).Select(r => r["lines"]!.AsArray().Single()!).ToList();
        lines.Select(l => l["outcome"]!.GetValue<string>()).Should().BeEquivalentTo(["held", "shortage"]);
        (await fixture.Database.ScalarAsync<long>($"SELECT coalesce(sum(quantity), 0) FROM resource_allocations WHERE equipment_id = '{item}' AND status = 'Held'")).Should().Be(6);
    }

    [Fact]
    public async Task A_line_for_an_event_that_can_no_longer_reserve_is_refused_with_the_reason()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10);
        await fixture.Database.ExecuteAsync($"UPDATE events SET status = 'Cancelled', cancelled_at = now(), cancellation_reason = 'test' WHERE id = '{s.EventId}'");
        var result = await JsonAsync(await RequestAsync(s, s.EventId, [(s.Word, [(item, 1)])]));
        var line = result["lines"]!.AsArray().Single()!;
        line["outcome"]!.GetValue<string>().Should().Be("refused");
        line["problem"]!.GetValue<string>().Should().Contain("event-not-reservable");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(0);
    }

    [Fact]
    public async Task Request_bodies_are_validated()
    {
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10);
        var bad = new List<(string Key, (Guid Id, int Quantity)[] Items)>[]
        {
            [],
            [(s.Word, [(item, 0)])],
            [(s.Word, [(item, 100_000)])],
            [(s.Word, [(item, 1), (item, 1)])],
            [(s.Word, [])],
            [("Not A Key", [(item, 1)])],
            [(s.Word, [(item, 1)]), (s.Word, [(item, 1)])],
        };
        foreach (var lines in bad)
        {
            (await RequestAsync(s, s.EventId, lines)).StatusCode.Should().Be(HttpStatusCode.BadRequest, string.Join(",", lines.Select(l => l.Key)));
        }

        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(0);
    }

    // ---- who may do what -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_organizer_the_attendee_the_resource_manager_and_the_service_identity_cannot_see_or_hold_for_this_event()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var item = await ItemAsync(s.Word, 10);
        var stranger = (await res.Venues.NewUserWithRoleAsync("EventOrganizer")).Token;
        var attendee = await res.Events.TokenAsync(EventKit.Attendee);
        var manager = await res.ManagerAsync();
        var line = new[] { (s.Word, new[] { (item, 1) }) };

        (await AuthApi.GetAsync(ai.Client, Url(s), stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { }, stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await RequestAsync(s, s.EventId, line, token: stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { }, attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await RequestAsync(s, s.EventId, line, token: attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await RequestAsync(s, s.EventId, line, token: manager)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, RunsUrl(s.EventId), new { }, manager)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(ai.Client, Url(s), null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ai.ServiceAsync(HttpMethod.Get, Url(s))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var allocate = await ai.ServiceAsync(HttpMethod.Post, AllocationsUrl(s.EventId),
            new { lines = new[] { new { needKey = s.Word, items = new[] { new { equipmentId = item, quantity = 1 } } } } });
        allocate.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        var direct = await ai.ServiceAsync(HttpMethod.Post, $"/api/v1/events/{s.EventId}/allocations",
            new { items = new[] { new { equipmentId = item, quantity = 1 } }, from = EventKit.Iso(s.From), to = EventKit.Iso(s.To) });
        direct.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{s.EventId}'")).Should().Be(0);
    }
}
