using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Notifications;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;

namespace EventFlow.IntegrationTests.Ai;

/// <summary>The run lifecycle from the planning request to the stored proposal, and its failure paths.</summary>
public class AiRunTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Fact]
    public async Task A_run_is_dispatched_once_reports_progress_and_ends_with_an_immutable_proposal()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, runId, organizer) = await ai.QueueRunAsync();
        (await ai.RunAsync(runId, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Queued");

        await ai.DispatchAsync();
        await ai.DispatchAsync();

        var call = ai.Service.Calls.Should().ContainSingle("an accepted run is sent once").Subject;
        var dispatchId = await ai.DispatchIdAsync(runId);
        call.Path.Should().Be("/v1/runs");
        call.IdempotencyKey.Should().Be(dispatchId.ToString("N"));
        call.Body["runId"]!.GetValue<Guid>().Should().Be(runId);
        call.Body["eventId"]!.GetValue<Guid>().Should().Be(eventId);
        var token = new JsonWebToken(call.Token);
        token.Issuer.Should().Be("eventflow-api");
        token.Audiences.Should().Equal("eventflow-ai-service");
        (token.ValidTo - token.IssuedAt).Should().BeLessThanOrEqualTo(TimeSpan.FromMinutes(2));
        var running = (await ai.RunAsync(runId, organizer))["run"]!;
        running["status"]!.GetValue<string>().Should().Be("Running");
        running["attemptCount"]!.GetValue<int>().Should().Be(1);

        (await ai.ProgressAsync(runId, dispatchId, "plan", 40)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ai.ProgressAsync(runId, dispatchId, "collect_context", 20)).StatusCode.Should().Be(HttpStatusCode.OK);
        var progress = await ai.RunAsync(runId, organizer);
        progress["run"]!["progressPercent"]!.GetValue<int>().Should().Be(40, "progress never goes backwards");
        progress["steps"]!.AsArray().Select(s => s!["stepKey"]!.GetValue<string>()).Should().Equal("collect_context", "plan");

        var body = await ai.ProposalAsync(runId, dispatchId);
        var submitted = await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body);
        submitted.StatusCode.Should().Be(HttpStatusCode.OK, await submitted.Content.ReadAsStringAsync());
        var proposalId = (await EventKit.JsonAsync(submitted))["proposalId"]!.GetValue<Guid>();
        var again = await EventKit.JsonAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body));
        again["proposalId"]!.GetValue<Guid>().Should().Be(proposalId, "a repeated submission returns the stored proposal");

        var done = await ai.RunAsync(runId, organizer);
        done["run"]!["status"]!.GetValue<string>().Should().Be("AwaitingReview");
        done["run"]!["progressPercent"]!.GetValue<int>().Should().Be(100);
        done["proposals"]!.AsArray().Should().ContainSingle()
            .Which!["venueOptions"]![0]!["priceEstimate"]!.GetValue<string>().Should().Be("1000.00");
        done["canCancel"]!.GetValue<bool>().Should().BeFalse();
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM ai_proposal_items WHERE proposal_id = '{proposalId}'"))
            .Should().Be(3);
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{eventId}'")).Should().Be("Draft");

        var change = () => fixture.Database.ExecuteAsync($"UPDATE ai_proposals SET payload = '{{}}'::jsonb WHERE id = '{proposalId}'");
        (await change.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("EF004");

        // The organizer and the approvers are told.
        await NotificationKit.RunDispatcherAsync(ai.Factory);
        var approver = await ai.Kit.TokenAsync(EventKit.Approver);
        foreach (var (user, link) in new[] { (organizer, $"/organizer/events/{eventId}/proposal"), (approver, $"/admin/ai-workflows/{runId}") })
        {
            var list = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/notifications?pageSize=50", user));
            list["items"]!.AsArray().Should().Contain(n =>
                n!["type"]!.GetValue<string>() == "ai.proposal_ready" && n["link"]!.GetValue<string>() == link);
        }

        (await ai.RunAsync(runId, approver))["canCancel"]!.GetValue<bool>().Should().BeFalse();
        (await fixture.Database.ScalarAsync<long>(
                $"SELECT count(*) FROM audit_logs WHERE entity_id = '{runId}' AND action IN ('ai.run_queued', 'ai.proposal_submitted')"))
            .Should().Be(2);
    }

    [Fact]
    public async Task A_failed_dispatch_backs_off_fails_the_run_after_the_last_attempt_and_can_be_retried()
    {
        await using var ai = new AiKit(fixture, s =>
        {
            s["AiService:MaxDispatchAttempts"] = "2";
            s["AiService:CircuitFailureThreshold"] = "100";
        });
        var (_, runId, organizer) = await ai.QueueRunAsync();
        var firstDispatch = await ai.DispatchIdAsync(runId);
        ai.Service.Status = HttpStatusCode.InternalServerError;

        await ai.DispatchAsync();
        await ai.DispatchAsync(); // still backing off
        ai.Service.Calls.Should().HaveCount(1);
        var waiting = (await ai.RunAsync(runId, organizer))["run"]!;
        waiting["status"]!.GetValue<string>().Should().Be("Queued");
        waiting["error"]!.GetValue<string>().Should().Be("The AI service refused the run (HTTP 500).");

        ai.Clock.Advance(TimeSpan.FromSeconds(11));
        await ai.DispatchAsync();
        ai.Service.Calls.Should().HaveCount(2);
        ai.Service.Calls.Select(c => c.IdempotencyKey).Distinct().Should().ContainSingle("redelivery keeps the key");
        var failed = await ai.RunAsync(runId, organizer);
        failed["run"]!["status"]!.GetValue<string>().Should().Be("Failed");
        failed["canRetry"]!.GetValue<bool>().Should().BeTrue();

        ai.Service.Status = HttpStatusCode.Accepted;
        var retried = await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{runId}/retry", accessToken: organizer);
        retried.StatusCode.Should().Be(HttpStatusCode.OK, await retried.Content.ReadAsStringAsync());
        (await ai.DispatchIdAsync(runId)).Should().NotBe(firstDispatch);
        await ai.DispatchAsync();
        (await ai.RunAsync(runId, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Running");

        // Callbacks of the first attempt are refused.
        await EventKit.ShouldBeProblemAsync(await ai.ProgressAsync(runId, firstDispatch, "plan", 10),
            HttpStatusCode.Conflict, "run-not-active");
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{runId}/retry", accessToken: organizer),
            HttpStatusCode.Conflict, "invalid-state");
    }

    [Fact]
    public async Task Repeated_failures_pause_all_calls_until_the_break_is_over()
    {
        // Runs left queued by other tests are cancelled so that only this test's three are due.
        await fixture.Database.ExecuteAsync("UPDATE outbox_messages SET processed_at = now() WHERE type = 'ai.run_requested'");
        await using var ai = new AiKit(fixture, s => s["AiService:CircuitFailureThreshold"] = "2");
        for (var i = 0; i < 3; i++)
        {
            await ai.QueueRunAsync();
        }

        ai.Service.Status = HttpStatusCode.ServiceUnavailable;
        await ai.DispatchAsync();
        ai.Service.Calls.Should().HaveCount(2, "the third run is not sent once the circuit opens");

        ai.Clock.Advance(TimeSpan.FromSeconds(30));
        await ai.DispatchAsync();
        ai.Service.Calls.Should().HaveCount(2);

        ai.Service.Status = HttpStatusCode.Accepted;
        ai.Clock.Advance(TimeSpan.FromSeconds(31));
        await ai.DispatchAsync();
        ai.Service.Calls.Should().HaveCount(5, "after the break the waiting runs are sent");
    }

    [Fact]
    public async Task Cancelling_and_replacing_a_run_stops_it()
    {
        await using var ai = new AiKit(fixture);
        var (eventId, first, organizer) = await ai.QueueRunAsync();
        var firstDispatch = await ai.DispatchIdAsync(first);
        var second = await ai.RequestPlanningAsync(eventId, organizer);
        (await ai.RunAsync(first, organizer))["run"]!["status"]!.GetValue<string>().Should().Be("Cancelled");
        await EventKit.ShouldBeProblemAsync(await ai.ProgressAsync(first, firstDispatch, "plan", 10),
            HttpStatusCode.Conflict, "run-not-active");

        var cancelled = await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{second}/cancel", accessToken: organizer);
        cancelled.StatusCode.Should().Be(HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync());
        await ai.DispatchAsync();
        ai.Service.Calls.Should().NotContain(c => c.Body["runId"]!.GetValue<Guid>() == first || c.Body["runId"]!.GetValue<Guid>() == second);
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{second}/cancel", accessToken: organizer),
            HttpStatusCode.Conflict, "invalid-state");
    }

    [Fact]
    public async Task A_run_that_goes_silent_or_reports_failure_is_failed_without_leaking_secrets()
    {
        await using var ai = new AiKit(fixture);
        var (_, stalled, organizer) = await ai.QueueRunAsync();
        var (_, reported, _) = await ai.QueueRunAsync();
        await ai.DispatchAsync();

        var error = "model refused: Bearer abc.def and someone@example.test";
        (await ai.ProgressAsync(reported, await ai.DispatchIdAsync(reported), "plan", 30, "Failed", error, failRun: true))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var failed = (await ai.RunAsync(reported, organizer))["run"]!;
        failed["status"]!.GetValue<string>().Should().Be("Failed");
        failed["error"]!.GetValue<string>().Should().Contain("model refused").And.NotContain("abc.def").And.NotContain("example.test");

        ai.Clock.Advance(TimeSpan.FromMinutes(16));
        await ai.DispatchAsync();
        (await ai.RunAsync(stalled, organizer))["run"]!["error"]!.GetValue<string>().Should().Be("The AI service stopped reporting progress.");

        fixture.Logs.Lines.Should().NotContain(l => l.Contains(ai.Secret, StringComparison.Ordinal));
        fixture.Logs.Lines.Should().NotContain(l => ai.Service.Calls.Any(c => l.Contains(c.Token, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Runs_of_other_organizers_look_missing()
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, _) = await ai.QueueRunAsync();
        var other = (await ai.Kit.NewOrganizerAsync()).Token;

        (await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/runs/{runId}", other)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(ai.Client, $"/api/v1/ai/workflows/{runId}", other)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(ai.Client, $"/api/v1/ai/runs/{runId}/cancel", accessToken: other))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/ai/runs", other));
        list["totalCount"]!.GetValue<int>().Should().Be(0);

        var admin = await ai.Kit.TokenAsync(EventKit.Admin);
        var all = await EventKit.JsonAsync(await AuthApi.GetAsync(ai.Client, "/api/v1/ai/runs?status=queued&pageSize=100", admin));
        all["items"]!.AsArray().Should().Contain(r => r!["id"]!.GetValue<Guid>() == runId);
        (await ai.RunAsync(runId, admin))["canCancel"]!.GetValue<bool>().Should().BeTrue();
    }

    [Theory]
    [InlineData("schemaVersion", "\"2.0\"")]
    [InlineData("costEstimate", """{"lines":[],"total":"1.00","currency":"LKR"}""")]
    [InlineData("venueOptions", """[{"venueId":"00000000-0000-0000-0000-000000000001","rank":1,"window":{"from":"2027-06-01T12:00:00Z","to":"2027-06-01T18:00:00Z"},"fitReasons":[],"conflicts":[],"priceEstimate":null,"currency":"LKR"}]""")]
    [InlineData("risks", "null")]
    public async Task An_invalid_proposal_is_refused_and_nothing_is_stored(string field, string value)
    {
        await using var ai = new AiKit(fixture);
        var (_, runId, _) = await ai.QueueRunAsync();
        var body = await ai.ProposalAsync(runId, await ai.DispatchIdAsync(runId));
        body[field] = JsonNode.Parse(value);

        await EventKit.ShouldBeProblemAsync(await ai.ServiceAsync(HttpMethod.Post, "/api/v1/ai/proposals", body),
            (HttpStatusCode)422, "invalid-proposal");
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM ai_proposals WHERE workflow_id = '{runId}'")).Should().Be(0);
    }
}
