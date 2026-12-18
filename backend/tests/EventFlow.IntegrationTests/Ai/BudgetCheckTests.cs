using System.Net;
using System.Security.Claims;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Budgeting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>
/// The budget check end to end: the rule results and closed candidate fixes, Apply fix through the budget service (stale and
/// race), the AI run on the existing lifecycle with intake validation and the rule-based fallback, the per-event AI cap, the
/// orchestrator view, the approver's AI panel and who may do what.
/// </summary>
public class BudgetCheckTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static int nextOffset = 700 + (Environment.TickCount % 200);

    private readonly ApprovalKit kit = new(fixture);

    private static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    private sealed record Scene(Guid EventId, string Organizer);

    /// <summary>A Draft event with a budget limit of 13000.00 and 15000.00 of manual lines: over the limit, fixable by trimming the banners.</summary>
    private async Task<Scene> SceneAsync()
    {
        var organizer = await kit.OrganizerAsync();
        var ev = await kit.Venues.DraftEventAsync(organizer, TimeSpan.FromDays(Interlocked.Add(ref nextOffset, 3)), expectedAttendance: 80);
        (await kit.CreateBudgetAsync(ev.Id, "13000.00", organizer)).StatusCode.Should().Be(HttpStatusCode.Created);
        await kit.ItemAsync(ev.Id, "Marketing", 10, "1000.00", organizer);
        await kit.ItemAsync(ev.Id, "Equipment", 1, "5000.00", organizer);
        return new Scene(ev.Id, organizer);
    }

    private static string Url(Guid eventId, string tail = "") => $"/api/v1/events/{eventId}/budget-check/{tail}";

    private async Task<JsonNode> CheckAsync(Scene s, HttpClient? client = null, string query = "")
    {
        var response = await AuthApi.GetAsync(client ?? kit.Client, Url(s.EventId) + query, s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await EventKit.JsonAsync(response);
    }

    private static JsonNode Rule(JsonNode check, string code) => check["rules"]!.AsArray().Single(r => r!["ruleCode"]!.GetValue<string>() == code)!;

    private Task<HttpResponseMessage> ApplyAsync(Scene s, string fixId, string? fingerprint = null, HttpClient? client = null, string? token = null) =>
        new EventKit(fixture).PostIdempotentAsync(Url(s.EventId, "fixes"), new { fixId, fingerprint }, token ?? s.Organizer, Guid.NewGuid().ToString());

    /// <summary>Fault injection: when the provenance row cannot be written, the budget change is rolled back with it.</summary>
    [Fact]
    public async Task A_failure_while_writing_the_provenance_row_rolls_the_budget_change_back()
    {
        var s = await SceneAsync();
        var options = fixture.Factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var validated = await new JsonWebTokenHandler().ValidateTokenAsync(s.Organizer, AccessTokenService.ValidationParameters(options));
        validated.IsValid.Should().BeTrue();

        using var scope = fixture.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = new ClaimsPrincipal(validated.ClaimsIdentity) };
        var budgets = scope.ServiceProvider.GetRequiredService<BudgetService>();

        var act = () => budgets.AddItemAsync(s.EventId, new BudgetItemCommand(BudgetCategory.Other, "Contingency", 1, 100m), CancellationToken.None,
            () => throw new InvalidOperationException("injected fault"));
        await act.Should().ThrowAsync<InvalidOperationException>();

        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("15000.00");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM budget_items i JOIN event_budgets b ON b.id = i.budget_id WHERE b.event_id = '{s.EventId}'")).Should().Be(2);
    }

    // ---- the deterministic check -----------------------------------------------------------------------------------

    [Fact]
    public async Task The_check_shows_the_backends_rule_results_and_a_closed_list_of_fixes_with_recomputed_effects()
    {
        var s = await SceneAsync();
        var check = await CheckAsync(s);

        check["provenance"]!.GetValue<string>().Should().Be("rule_based");
        check["authority"]!.GetValue<string>().Should().Contain("only compliance verdict");
        check["hasBlockingFailures"]!.GetValue<bool>().Should().BeTrue();
        var total = Rule(check, "TOTAL_WITHIN_LIMIT");
        total["passed"]!.GetValue<bool>().Should().BeFalse();
        total["explanationSource"]!.GetValue<string>().Should().Be("template");
        total["explanation"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();

        var fixes = check["fixes"]!.AsArray();
        fixes.Should().NotBeEmpty();
        var fix = fixes[0]!["fix"]!;
        fix["effect"]!["failingAfter"]!.GetValue<int>().Should().BeLessThan(fix["effect"]!["failingBefore"]!.GetValue<int>());
        fixes[0]!["recommendedBy"]!.GetValue<string>().Should().Be("rules");

        // Reading changes nothing: the budget still has its two lines and 15000.00.
        var budget = await kit.BudgetAsync(s.EventId, s.Organizer);
        budget["planned"]!.GetValue<string>().Should().Be("15000.00");
    }

    [Fact]
    public async Task Apply_fix_changes_the_budget_through_the_budget_service_once_and_a_stale_check_is_refused()
    {
        var s = await SceneAsync();
        var check = await CheckAsync(s);
        var fingerprint = check["fingerprint"]!.GetValue<string>();
        var best = check["fixes"]![0]!["fix"]!["id"]!.GetValue<string>();

        var stale = await ApplyAsync(s, best, fingerprint: "00000000");
        await EventKit.ShouldBeProblemAsync(stale, HttpStatusCode.Conflict, "stale-fix");

        var applied = await ApplyAsync(s, best, fingerprint);
        applied.StatusCode.Should().Be(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync());
        var after = await EventKit.JsonAsync(applied);
        after["outcome"]!.GetValue<string>().Should().Be("applied");
        Rule(after["check"]!, "TOTAL_WITHIN_LIMIT")["passed"]!.GetValue<bool>().Should().BeTrue("the engine, not the AI, says it now passes");
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("13000.00");

        // The same fix again is no longer a candidate of the new budget: stale, not applied twice.
        await EventKit.ShouldBeProblemAsync(await ApplyAsync(s, best, fingerprint), HttpStatusCode.Conflict, "stale-fix");
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("13000.00");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'ai.budget_fix_applied' AND entity_id = '{s.EventId}'")).Should().Be(1);
    }

    [Fact]
    public async Task Two_applies_of_the_same_fix_at_once_change_the_budget_once()
    {
        var s = await SceneAsync();
        var check = await CheckAsync(s);
        var fingerprint = check["fingerprint"]!.GetValue<string>();
        var best = check["fixes"]![0]!["fix"]!["id"]!.GetValue<string>();

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => ApplyAsync(s, best, fingerprint)));
        results.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, string.Join(" | ", results.Select(r => r.StatusCode)));
        results.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("13000.00");
    }

    [Fact]
    public async Task A_fix_that_is_not_a_candidate_is_refused_and_nothing_changes()
    {
        var s = await SceneAsync();
        await EventKit.ShouldBeProblemAsync(await ApplyAsync(s, "reduce_quantity:" + Guid.NewGuid().ToString("N")), HttpStatusCode.Conflict, "stale-fix");
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("15000.00");
    }

    // ---- the AI run --------------------------------------------------------------------------------------------------

    private static JsonObject Body(JsonObject proposal, object advice)
    {
        proposal["venueOptions"] = new JsonArray();
        proposal["resourcePlan"] = new JsonArray();
        proposal["requiredApprovals"] = new JsonArray();
        proposal["risks"] = new JsonArray();
        proposal["costEstimate"] = JsonNode.Parse("""{"lines":[],"total":"0.00","currency":"LKR"}""");
        proposal["budgetAdvice"] = System.Text.Json.JsonSerializer.SerializeToNode(advice, AuthApi.Json);
        return proposal;
    }

    private async Task<(Guid RunId, Guid DispatchId, JsonNode Sent)> RunAsync(AiKit ai, Scene s)
    {
        var response = await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, s.Organizer);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var runId = (await EventKit.JsonAsync(response))["runId"]!.GetValue<Guid>();
        await ai.DispatchAsync();
        return (runId, await ai.DispatchIdAsync(runId), ai.Service.Calls.Last(c => c.Body["runId"]!.GetValue<Guid>() == runId).Body);
    }

    [Fact]
    public async Task A_valid_answer_becomes_ai_assisted_text_over_the_backends_numbers_and_never_changes_the_budget()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var (runId, dispatchId, sent) = await RunAsync(ai, s);
        sent["budget"]!["fixes"]!.AsArray().Should().NotBeEmpty();
        sent["budget"]!["rules"]!.AsArray().Any(r => r!["passed"]!.GetValue<bool>() == false).Should().BeTrue();
        sent.ToJsonString().Should().NotContain("@").And.NotContain("password");
        var fixId = sent["budget"]!["fixes"]![0]!["id"]!.GetValue<string>();

        var body = Body(await ai.ProposalAsync(runId, dispatchId), new
        {
            explanations = new[] { new { ruleCode = "TOTAL_WITHIN_LIMIT", text = "The plan is over the limit; trimming the banners is the smallest change." } },
            recommendations = new[] { new { fixId, reason = "Fewest lines touched.", tradeOff = "Fewer banners." } },
            risks = new[] { "Late changes may reopen the check." },
        });
        var submitted = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body);
        submitted.StatusCode.Should().Be(HttpStatusCode.OK, await submitted.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(submitted))["status"]!.GetValue<string>().Should().Be("Validated");

        var check = await CheckAsync(s, ai.Client);
        check["provenance"]!.GetValue<string>().Should().Be("ai_assisted");
        Rule(check, "TOTAL_WITHIN_LIMIT")["explanationSource"]!.GetValue<string>().Should().Be("ai");
        Rule(check, "TOTAL_WITHIN_LIMIT")["passed"]!.GetValue<bool>().Should().BeFalse("AI text never changes a verdict");
        check["fixes"]![0]!["fix"]!["id"]!.GetValue<string>().Should().Be(fixId);
        check["fixes"]![0]!["recommendedBy"]!.GetValue<string>().Should().Be("ai");
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("15000.00");

        // After the budget changes the old advice no longer matches: the check says so and falls back.
        (await ApplyAsync(s, fixId)).StatusCode.Should().Be(HttpStatusCode.OK);
        await kit.ItemAsync(s.EventId, "Marketing", 1, "100.00", s.Organizer);
        var later = await CheckAsync(s, ai.Client);
        later["stale"]!.GetValue<bool>().Should().BeTrue();
        later["provenance"]!.GetValue<string>().Should().Be("rule_based");
    }

    [Theory]
    [InlineData("unknown_fix")]
    [InlineData("model_number")]
    [InlineData("duplicate")]
    [InlineData("saving")]
    public async Task An_answer_that_invents_a_fix_a_number_or_repeats_one_is_kept_as_invalid_and_the_rule_based_check_stays(string breakage)
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var (runId, dispatchId, sent) = await RunAsync(ai, s);
        var fixId = sent["budget"]!["fixes"]![0]!["id"]!.GetValue<string>();
        object advice = breakage switch
        {
            "unknown_fix" => new { explanations = Array.Empty<object>(), recommendations = new[] { new { fixId = "reduce_quantity:" + Guid.NewGuid().ToString("N"), reason = "Cheaper." } } },
            "model_number" => new { explanations = new[] { new { ruleCode = "TOTAL_WITHIN_LIMIT", text = "Cut 4321.99 from the plan." } }, recommendations = Array.Empty<object>() },
            "duplicate" => new { explanations = Array.Empty<object>(), recommendations = new[] { new { fixId, reason = "a" }, new { fixId, reason = "b" } } },
            _ => new { explanations = Array.Empty<object>(), recommendations = new[] { new { fixId, reason = "r", estimatedSaving = "2000.00" } } },
        };

        var submitted = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", Body(await ai.ProposalAsync(runId, dispatchId), advice));
        (await EventKit.JsonAsync(submitted))["status"]!.GetValue<string>().Should().Be("Invalid");
        var check = await CheckAsync(s, ai.Client);
        check["provenance"]!.GetValue<string>().Should().Be("rule_based");
        check["ai"]!["state"]!.GetValue<string>().Should().Be("rejected");
        check["fixes"]!.AsArray().Should().NotBeEmpty("the fallback still answers");
    }

    [Fact]
    public async Task A_failed_run_falls_back_to_the_rule_based_check_and_only_the_budget_run_may_carry_budget_advice()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var (runId, dispatchId, _) = await RunAsync(ai, s);
        (await ai.ProgressAsync(runId, dispatchId, "explain", 40, "Failed", "AI quota reached, try later", failRun: true)).EnsureSuccessStatusCode();
        var check = await CheckAsync(s, ai.Client);
        check["provenance"]!.GetValue<string>().Should().Be("rule_based");
        check["ai"]!["state"]!.GetValue<string>().Should().Be("failed");

        // A planning run cannot carry budget advice.
        var (_, planRun, _) = await ai.QueueRunAsync();
        await ai.DispatchAsync();
        var bad = Body(await ai.ProposalAsync(planRun, await ai.DispatchIdAsync(planRun)), new { explanations = Array.Empty<object>(), recommendations = Array.Empty<object>() });
        (await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", bad)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Nothing_to_explain_and_a_second_active_run_are_conflicts_and_the_ai_must_be_enabled()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        (await RunAsync(ai, s)).RunId.Should().NotBeEmpty();
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, s.Organizer), HttpStatusCode.Conflict, "invalid-state");

        var passing = await kit.Venues.DraftEventAsync(s.Organizer, TimeSpan.FromDays(Interlocked.Add(ref nextOffset, 3)));
        (await kit.CreateBudgetAsync(passing.Id, "100000.00", s.Organizer)).EnsureSuccessStatusCode();
        foreach (var category in new[] { "Other", "Marketing", "Equipment", "Staffing" })
        {
            await kit.ItemAsync(passing.Id, category, 1, category == "Other" ? "1000.00" : "3000.00", s.Organizer);
        }

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, Url(passing.Id, "runs"), new { }, s.Organizer), HttpStatusCode.Conflict, "no-candidates");

        // Without the AI service the same request is 501, while the check itself keeps answering.
        (await AuthApi.PostAsync(kit.Client, Url(s.EventId, "runs"), new { }, s.Organizer)).StatusCode.Should().Be(HttpStatusCode.NotImplemented);
        (await CheckAsync(s)).Should().NotBeNull();
    }

    [Fact]
    public async Task The_event_has_a_daily_cap_on_ai_runs_and_the_message_says_so()
    {
        await using var ai = new AiKit(fixture, settings => settings["AiService:MaxRunsPerEventPerDay"] = "2");
        var s = await SceneAsync();
        var first = await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, s.Organizer);
        first.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var runId = (await EventKit.JsonAsync(first))["runId"]!.GetValue<Guid>();
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{runId}/cancel", new { }, s.Organizer)).EnsureSuccessStatusCode();
        var second = await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, s.Organizer);
        second.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var secondId = (await EventKit.JsonAsync(second))["runId"]!.GetValue<Guid>();
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{secondId}/cancel", new { }, s.Organizer)).EnsureSuccessStatusCode();

        var capped = await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, s.Organizer);
        await EventKit.ShouldBeProblemAsync(capped, HttpStatusCode.TooManyRequests, "ai-event-cap");
        (await capped.Content.ReadAsStringAsync()).Should().Contain("AI quota reached, try later");
        (await CheckAsync(s, ai.Client))["rules"]!.AsArray().Should().NotBeEmpty("the rule-based check is unaffected by the cap");
    }

    // ---- the orchestrator --------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_workflow_view_lists_the_stages_and_checkpoints_and_starts_stages_each_on_its_own()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var view = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/events/{s.EventId}/ai-workflow/", s.Organizer));
        view["stages"]!.AsArray().Select(x => x!["kind"]!.GetValue<string>())
            .Should().Equal("planning", "venue_search", "resource_search", "budget_check");
        view["stages"]!.AsArray().Should().OnlyContain(x => x!["status"]!.GetValue<string>() == "not_started");
        view["checkpoints"]!.AsArray().Should().OnlyContain(x => x!["done"]!.GetValue<bool>() == false);
        view["quota"]!["used"]!.GetValue<int>().Should().Be(0);

        var started = await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/ai-workflow/stages",
            new { kinds = new[] { "venue_search", "resource_search", "budget_check" } }, s.Organizer);
        started.StatusCode.Should().Be(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
        var outcomes = (await EventKit.JsonAsync(started))["outcomes"]!.AsArray();
        outcomes.Should().HaveCount(3);
        outcomes.Single(o => o!["kind"]!.GetValue<string>() == "budget_check")!["started"]!.GetValue<bool>().Should().BeTrue();
        // The venue and equipment stages may be refused (no candidates here); a refusal carries its reason and stops nothing.
        outcomes.Where(o => !o!["started"]!.GetValue<bool>()).Should().OnlyContain(o => !string.IsNullOrEmpty(o!["problemType"]!.GetValue<string>()));

        var after = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/events/{s.EventId}/ai-workflow/", s.Organizer));
        after["stages"]!.AsArray().Single(x => x!["kind"]!.GetValue<string>() == "budget_check")!["status"]!.GetValue<string>().Should().Be("queued");
        after["hasActiveRuns"]!.GetValue<bool>().Should().BeTrue();

        var cancelled = await EventKit.JsonAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/ai-workflow/cancel", new { }, s.Organizer));
        cancelled["cancelled"]!.GetValue<int>().Should().BeGreaterThan(0);
        cancelled["workflow"]!["hasActiveRuns"]!.GetValue<bool>().Should().BeFalse();
        (await kit.BudgetAsync(s.EventId, s.Organizer))["planned"]!.GetValue<string>().Should().Be("15000.00", "cancelling never touches the budget");

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{s.EventId}/ai-workflow/stages", new { kinds = new[] { "planning" } }, s.Organizer),
            HttpStatusCode.BadRequest, "validation");
    }

    // ---- the approver's panel ------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_approver_sees_which_ai_ran_what_people_applied_and_the_backends_verdict_stays_the_only_one()
    {
        await using var ai = new AiKit(fixture);
        var prepared = await kit.PreparedEventAsync(totalLimit: "1000000.00", withEquipment: false);
        var organizer = await kit.OrganizerAsync();
        await kit.ItemAsync(prepared.EventId, "Marketing", 10, "40000.00", organizer); // a single line far above 40 % of the total: a warning rule fails
        var s = new Scene(prepared.EventId, organizer);

        var (runId, dispatchId, sent) = await RunAsync(ai, s);
        var fixId = sent["budget"]!["fixes"]![0]!["id"]!.GetValue<string>();
        var body = Body(await ai.ProposalAsync(runId, dispatchId), new
        {
            explanations = new[] { new { ruleCode = "SINGLE_ITEM_MAX_SHARE", text = "One line dominates the total." } },
            recommendations = new[] { new { fixId, reason = "Smaller dominant line." } },
        });
        (await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body)).EnsureSuccessStatusCode();
        var fingerprint = (await CheckAsync(s, ai.Client))["fingerprint"]!.GetValue<string>();
        (await ApplyAsync(s, fixId, fingerprint)).StatusCode.Should().Be(HttpStatusCode.OK);

        var requestId = await kit.SubmittedAsync(prepared.EventId, organizer);
        var approver = await kit.ApproverAsync();
        var panel = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/approvals/{requestId}/ai-assistance", approver));
        panel["used"]!.GetValue<bool>().Should().BeTrue();
        panel["runs"]!.AsArray().Any(r => r!["kind"]!.GetValue<string>() == "budget_check" && r["ai"]!.GetValue<bool>()).Should().BeTrue();
        panel["humanActions"]!.AsArray().Any(a => a!["action"]!.GetValue<string>() == "ai.budget_fix_applied").Should().BeTrue();
        panel["statement"]!.GetValue<string>().Should().Contain("only compliance verdict");

        // An approval nobody asked about, and a caller who may not decide approvals, get nothing.
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/approvals/{Guid.NewGuid()}/ai-assistance", approver)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/approvals/{requestId}/ai-assistance", organizer)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---- who may do what ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Strangers_attendees_and_the_service_identity_cannot_read_run_or_apply()
    {
        await using var ai = new AiKit(fixture);
        var s = await SceneAsync();
        var stranger = (await kit.Venues.NewUserWithRoleAsync("EventOrganizer")).Token;
        var attendee = await kit.Events.TokenAsync(EventKit.Attendee);
        (await AuthApi.GetAsync(ai.Client, Url(s.EventId), stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, Url(s.EventId, "runs"), new { }, attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ApplyAsync(s, "reduce_quantity:x", token: stranger)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ApplyAsync(s, "reduce_quantity:x", token: attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(ai.Client, Url(s.EventId), null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The AI service identity can submit proposals, nothing else: it cannot read the check, start stages or apply a fix.
        (await ai.ServiceAsync(HttpMethod.Get, Url(s.EventId))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ai.ServiceAsync(HttpMethod.Post, Url(s.EventId, "fixes"), new { fixId = "x" })).StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        (await ai.ServiceAsync(HttpMethod.Post, Url(s.EventId, "runs"), new { })).StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        (await ai.ServiceAsync(HttpMethod.Post, $"/api/v1/events/{s.EventId}/ai-workflow/stages", new { kinds = new[] { "budget_check" } }))
            .StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }
}
