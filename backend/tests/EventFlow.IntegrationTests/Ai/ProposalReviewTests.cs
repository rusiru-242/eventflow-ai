using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Notifications;
using FluentAssertions;
using Npgsql;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>Planning proposals: validation on intake, the organizer's accept and reject, who may do what, and no leaks.</summary>
public class ProposalReviewTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response) => await EventKit.JsonAsync(response);

    private static async Task<List<string>> NotificationTypesAsync(AiKit ai, string token, Guid linkId)
    {
        await NotificationKit.RunDispatcherAsync(ai.Factory);
        var list = await JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/notifications?pageSize=100", token));
        return [.. list["items"]!.AsArray().Where(n => n!["link"]!.GetValue<string>().Contains(linkId.ToString(), StringComparison.OrdinalIgnoreCase))
            .Select(n => n!["type"]!.GetValue<string>())];
    }

    [Fact]
    public async Task A_good_plan_is_validated_rule_by_rule_and_the_organizer_and_approvers_are_told()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, runId, proposalId, organizer, response) = await ai.SubmitPlanAsync();

        (await JsonAsync(response))["status"]!.GetValue<string>().Should().Be("Validated");
        var validation = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}/validation", organizer));
        validation["valid"]!.GetValue<bool>().Should().BeTrue();
        var rules = validation["results"]!.AsArray().ToList();
        rules.Select(r => r!["ruleCode"]!.GetValue<string>()).Should().Contain(["PLAN_PRESENT", "AGENDA_WITHIN_EVENT", "CURRENCY", "NO_LINKS"]);
        rules.Should().OnlyContain(r => r!["passed"]!.GetValue<bool>());

        var proposal = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}", organizer));
        proposal["status"]!.GetValue<string>().Should().Be("Validated");
        proposal["plan"]!["agenda"]!.AsArray().Should().HaveCount(2);
        proposal["validation"]!.AsArray().Should().HaveCount(rules.Count);
        (await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs/{runId}", organizer)))["proposals"]![0]!["plan"].Should().NotBeNull();

        (await NotificationTypesAsync(ai, organizer, eventId)).Should().Contain("ai.proposal_ready").And.NotContain("ai.proposal_invalid");
        (await NotificationTypesAsync(ai, await ai.Kit.TokenAsync(EventKit.Approver), runId)).Should().Contain("ai.proposal_ready");
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{eventId}'")).Should().Be("Draft");
    }

    [Fact]
    public async Task A_plan_that_breaks_a_rule_is_kept_as_invalid_with_reasons_and_cannot_be_accepted()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, _, proposalId, organizer, response) = await ai.SubmitPlanAsync(plan =>
        {
            plan["budgetOutline"]!["currency"] = "USD";
            plan["agenda"]!.AsArray().Add(JsonNode.Parse("""{"title":"Too late","startOffsetMinutes":600,"durationMinutes":60}"""));
            plan["assumptions"] = new JsonArray("Pay at https://evil.example/now");
        });

        (await JsonAsync(response))["status"]!.GetValue<string>().Should().Be("Invalid");
        var validation = await JsonAsync(await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}/validation", organizer));
        validation["valid"]!.GetValue<bool>().Should().BeFalse();
        var failed = validation["results"]!.AsArray().Where(r => !r!["passed"]!.GetValue<bool>()).Select(r => r!["ruleCode"]!.GetValue<string>());
        failed.Should().Contain(["CURRENCY", "AGENDA_WITHIN_EVENT", "NO_LINKS"]);
        validation.ToJsonString().Should().NotContain("evil.example", "the reasons are ours, not the proposal's text");

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, organizer),
            HttpStatusCode.Conflict, "invalid-state");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM budget_items bi JOIN event_budgets b ON b.id = bi.budget_id WHERE b.event_id = '{eventId}'"))
            .Should().Be(0);

        var types = await NotificationTypesAsync(ai, organizer, eventId);
        types.Should().Contain("ai.proposal_invalid").And.NotContain("ai.proposal_ready");
        (await NotificationTypesAsync(ai, await ai.Kit.TokenAsync(EventKit.Approver), eventId)).Should().NotContain("ai.proposal_invalid");
    }

    [Fact]
    public async Task Accepting_applies_the_budget_outline_once_leaves_the_rest_proposal_only_and_is_audited()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, _, proposalId, organizer, _) = await ai.SubmitPlanAsync();
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{eventId}/budget", new { totalLimit = "500000.00" }, organizer))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var accepted = await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, organizer);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
        var result = await JsonAsync(accepted);
        result["applied"]!.AsArray().Select(a => a!.GetValue<string>()).Should().Equal("budgetOutline");
        result["proposalOnly"]!.AsArray().Select(a => a!["section"]!.GetValue<string>())
            .Should().BeEquivalentTo("agenda", "tasks", "venueCriteria", "equipmentNeeds", "assumptions");
        result["proposal"]!["status"]!.GetValue<string>().Should().Be("Approved");

        var lines = $"SELECT count(*) FROM budget_items bi JOIN event_budgets b ON b.id = bi.budget_id WHERE b.event_id = '{eventId}' AND bi.source = 'AIProposal'";
        (await fixture.Database.ScalarAsync<long>(lines)).Should().Be(2);
        (await fixture.Database.ScalarAsync<decimal>(
            $"SELECT sum(bi.amount) FROM budget_items bi JOIN event_budgets b ON b.id = bi.budget_id WHERE b.event_id = '{eventId}'")).Should().Be(60000m);
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{eventId}'")).Should().Be("Draft", "accepting never moves the event");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM venue_reservations WHERE event_id = '{eventId}'")).Should().Be(0);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{eventId}'")).Should().Be(0);

        var changes = await fixture.Database.ScalarAsync<string>(
            $"SELECT changes::text FROM audit_logs WHERE action = 'ai.proposal_accepted' AND entity_id = '{proposalId}'");
        changes.Should().Contain("\"before\"").And.Contain("\"after\"").And.Contain("budgetOutline");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE action = 'budget.item_added' AND changes::text LIKE '%AIProposal%' AND changes::text LIKE '%{eventId}%'"))
            .Should().Be(2);

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, organizer),
            HttpStatusCode.Conflict, "invalid-state");
        (await fixture.Database.ScalarAsync<long>(lines)).Should().Be(2, "a second accept adds nothing");

        var change = () => fixture.Database.ExecuteAsync($"UPDATE ai_proposals SET payload = '{{}}'::jsonb WHERE id = '{proposalId}'");
        (await change.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("EF004", "only the status may change");
    }

    [Fact]
    public async Task Without_a_budget_nothing_is_applied_and_the_outline_stays_on_the_proposal()
    {
        await using var ai = new AiKit(fixture);
        var (_, _, proposalId, organizer, _) = await ai.SubmitPlanAsync();

        var result = await JsonAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, organizer));

        result["applied"]!.AsArray().Should().BeEmpty();
        result["proposalOnly"]!.AsArray().Select(a => a!["section"]!.GetValue<string>()).Should().Contain("budgetOutline");
        result["proposalOnly"]!.AsArray().Single(a => a!["section"]!.GetValue<string>() == "budgetOutline")!["reason"]!
            .GetValue<string>().Should().Contain("no budget");
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_applies_nothing_and_is_audited_with_it()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, _, proposalId, organizer, _) = await ai.SubmitPlanAsync();
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/events/{eventId}/budget", new { totalLimit = "500000.00" }, organizer)).EnsureSuccessStatusCode();
        var url = $"/api/v1/proposals/{proposalId}/reject";

        (await AuthApi.PostAsync(ai.Client, url, new { reason = " " }, organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var rejected = await JsonAsync(await AuthApi.PostAsync(ai.Client, url, new { reason = "The agenda is too short." }, organizer));

        rejected["proposal"]!["status"]!.GetValue<string>().Should().Be("Rejected");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM budget_items bi JOIN event_budgets b ON b.id = bi.budget_id WHERE b.event_id = '{eventId}'"))
            .Should().Be(0);
        (await fixture.Database.ScalarAsync<string>($"SELECT changes::text FROM audit_logs WHERE action = 'ai.proposal_rejected' AND entity_id = '{proposalId}'"))
            .Should().Contain("The agenda is too short.");
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/proposals/{proposalId}/accept", new { }, organizer),
            HttpStatusCode.Conflict, "invalid-state");
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, url, new { reason = "Again" }, organizer), HttpStatusCode.Conflict, "invalid-state");
    }

    [Fact]
    public async Task Only_the_organizer_of_the_event_reviews_its_proposal()
    {
        await using var ai = new AiKit(fixture);
        var (_, _, proposalId, owner, _) = await ai.SubmitPlanAsync();
        var other = await ai.Kit.NewOrganizerAsync();
        var approver = await ai.Kit.TokenAsync(EventKit.Approver);
        var attendee = await ai.Kit.TokenAsync(EventKit.Attendee);
        var accept = $"/api/v1/proposals/{proposalId}/accept";
        var reject = $"/api/v1/proposals/{proposalId}/reject";

        foreach (var url in new[] { accept, reject })
        {
            (await AuthApi.PostAsync(ai.Client, url, new { reason = "x" }, other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound, "someone else's proposal looks missing");
            (await AuthApi.PostAsync(ai.Client, url, new { reason = "x" }, approver)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await AuthApi.PostAsync(ai.Client, url, new { reason = "x" }, attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await AuthApi.PostAsync(ai.Client, url, new { reason = "x" }, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await ai.ServiceAsync(HttpMethod.Post, url, new { reason = "x" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the AI service cannot accept or reject");
        }

        (await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}", approver)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}", owner)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/proposals/{proposalId}", attendee)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ai.ServiceAsync(HttpMethod.Get, $"/api/v1/proposals/{proposalId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM ai_proposals WHERE id = '{proposalId}'")).Should().Be("Validated");
    }

    [Fact]
    public async Task Responses_never_carry_prompts_or_raw_model_output()
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, proposalId, organizer, _) = await ai.SubmitPlanAsync();
        var admin = await ai.Kit.TokenAsync(EventKit.Admin);
        var forbidden = new[] { "prompt", "systemprompt", "rawresponse", "response", "completion", "messages", "instructions", "toolcalls", "arguments", "apikey" };

        foreach (var (url, token) in new[]
                 {
                     ($"/api/v1/ai/runs/{runId}", organizer), ($"/api/v1/ai/runs/{runId}", admin), ("/api/v1/ai/runs?pageSize=100", admin),
                     ($"/api/v1/proposals/{proposalId}", organizer), ($"/api/v1/proposals/{proposalId}/validation", organizer),
                     ($"/api/v1/ai/workflows/{runId}", organizer), ($"/api/v1/ai/workflows/{runId}/steps", organizer),
                 })
        {
            var response = await AuthApi.GetAsync(ai.Client, url, token);
            response.StatusCode.Should().Be(HttpStatusCode.OK, url);
            var names = new List<string>();
            Collect(await JsonAsync(response), names);
            names.Select(n => n.ToLowerInvariant()).Should().NotIntersectWith(forbidden, url);
        }
    }

    [Fact]
    public async Task Rows_without_a_dispatch_are_marked_as_samples_and_real_runs_are_not()
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, _, organizer, _) = await ai.SubmitPlanAsync();

        (await ai.RunAsync(runId, organizer))["run"]!["isSample"]!.GetValue<bool>().Should().BeFalse();
        (await ai.RunAsync(runId, organizer))["run"]!["tokensUsed"]!.GetValue<int>().Should().BeGreaterThanOrEqualTo(0);

        // Seeded demo workflows were never dispatched: they carry no correlation id.
        await fixture.Database.ExecuteAsync($"UPDATE ai_workflows SET correlation_id = NULL WHERE id = '{runId}'");
        (await ai.RunAsync(runId, organizer))["run"]!["isSample"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task A_finished_run_reports_its_latency_and_each_steps_times()
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, _, organizer, _) = await ai.SubmitPlanAsync();
        await fixture.Database.ExecuteAsync(
            $"UPDATE ai_workflows SET started_at = '2026-12-01T10:00:00Z', finished_at = '2026-12-01T10:00:04.250Z' WHERE id = '{runId}'");
        await fixture.Database.ExecuteAsync(
            $"INSERT INTO ai_workflow_steps (id, workflow_id, step_key, agent, status, started_at, finished_at) VALUES (gen_random_uuid(), '{runId}', 'latency_probe', 'test', 'Succeeded', '2026-12-01T10:00:01Z', '2026-12-01T10:00:03Z')");

        var admin = await ai.Kit.TokenAsync(EventKit.Admin);
        var detail = await ai.RunAsync(runId, admin);
        detail["run"]!["durationMs"]!.GetValue<long>().Should().Be(4250);
        var step = detail["steps"]!.AsArray().Single(s => s!["stepKey"]!.GetValue<string>() == "latency_probe")!;
        (step["finishedAt"]!.GetValue<DateTime>() - step["startedAt"]!.GetValue<DateTime>()).Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task A_run_that_has_not_finished_has_no_latency()
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, _, organizer, _) = await ai.SubmitPlanAsync();
        await fixture.Database.ExecuteAsync($"UPDATE ai_workflows SET finished_at = NULL WHERE id = '{runId}'");

        (await ai.RunAsync(runId, organizer))["run"]!["durationMs"].Should().BeNull();
    }

    private static void Collect(JsonNode? node, List<string> names)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, child) in o)
                {
                    names.Add(name);
                    Collect(child, names);
                }

                break;
            case JsonArray a:
                foreach (var child in a)
                {
                    Collect(child, names);
                }

                break;
        }
    }
}
