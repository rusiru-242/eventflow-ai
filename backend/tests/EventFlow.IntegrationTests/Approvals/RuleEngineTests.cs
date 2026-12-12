using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 test 3: the rule engine end to end (Blocking prevents submission, Warnings are allowed and recorded) and rule admin.</summary>
public class RuleEngineTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task A_blocking_failure_prevents_submission_and_warnings_are_returned_and_recorded()
    {
        var prepared = await kit.PreparedEventAsync(totalLimit: "1.00");

        var evaluation = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{prepared.EventId}/budget/evaluation",
            await kit.OrganizerAsync()));
        evaluation["hasBlockingFailures"]!.GetValue<bool>().Should().BeTrue();
        evaluation["results"]!.AsArray().Should().Contain(r =>
            r!["ruleCode"]!.GetValue<string>() == "TOTAL_WITHIN_LIMIT" && !r["passed"]!.GetValue<bool>());

        var refused = await kit.SubmitAsync(prepared.EventId);
        await EventKit.ShouldBeProblemAsync(refused, HttpStatusCode.Conflict, "not-ready-for-approval");
        var problem = await EventKit.JsonAsync(refused);
        problem["ruleFailures"]!.AsArray().Select(r => r!["ruleCode"]!.GetValue<string>()).Should().Equal("TOTAL_WITHIN_LIMIT");
        (await kit.EventStatusAsync(prepared.EventId)).Should().Be("Draft");
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE event_id = '{prepared.EventId}'")).Should().Be(0);

        // Raise the limit: only warnings remain (venue share, single item, no contingency) and submission goes through.
        var etag = (await kit.GetBudgetAsync(prepared.EventId)).Headers.ETag!.Tag;
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{prepared.EventId}/budget", new { totalLimit = "1000000.00" },
            await kit.OrganizerAsync(), etag)).StatusCode.Should().Be(HttpStatusCode.OK);
        var submitted = await kit.SubmitAsync(prepared.EventId);
        submitted.StatusCode.Should().Be(HttpStatusCode.OK, await submitted.Content.ReadAsStringAsync());
        var body = await EventKit.JsonAsync(submitted);
        var warnings = body["warnings"]!.AsArray().Select(w => w!["ruleCode"]!.GetValue<string>()).ToList();
        warnings.Should().Contain("CONTINGENCY_MIN").And.OnlyContain(w => w != "TOTAL_WITHIN_LIMIT");
        body["warnings"]!.AsArray().Should().OnlyContain(w => w!["severity"]!.GetValue<string>() == "Warning");

        var requestId = body["request"]!["id"]!.GetValue<Guid>();
        (await kit.CountAsync(
                $"SELECT count(*) FROM audit_logs WHERE action = 'approval.requested' AND entity_id = '{requestId}' AND changes::text LIKE '%CONTINGENCY_MIN%'"))
            .Should().Be(1, "warnings are recorded with the request");
    }

    [Fact]
    public async Task Rules_are_validated_deactivated_not_deleted_and_change_the_evaluation()
    {
        var admin = await kit.AdminAsync();
        var invalid = await AuthApi.PostAsync(kit.Client, "/api/v1/budget-rules", new
        {
            code = "CATERING_CAP", name = "Catering cap", ruleType = "CategoryShareMax", parameters = new { category = "Food", maxPercent = 150 },
            severity = "Blocking",
        }, admin);
        await EventKit.ShouldBeProblemAsync(invalid, HttpStatusCode.UnprocessableEntity, "invalid-rule-parameters");
        var errors = (await EventKit.JsonAsync(invalid))["errors"]!.AsObject().Select(e => e.Key).ToList();
        errors.Should().BeEquivalentTo("parameters.category", "parameters.maxPercent");

        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/budget-rules", new
        {
            code = "CATERING_CAP", name = "Catering at most 10%", ruleType = "CategoryShareMax",
            parameters = new { maxPercent = 10, category = "Catering" }, severity = "Blocking",
        }, admin);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var rule = await EventKit.JsonAsync(created);
        rule["parameters"]!.ToJsonString().Should().Be("""{"category":"Catering","maxPercent":10}""");
        var duplicate = await AuthApi.PostAsync(kit.Client, "/api/v1/budget-rules", new
        {
            code = "CATERING_CAP", name = "Again", ruleType = "TotalWithinLimit", parameters = new { }, severity = "Warning",
        }, admin);
        await EventKit.ShouldBeProblemAsync(duplicate, HttpStatusCode.Conflict, "duplicate-code");

        var ev = (await kit.Venues.DraftEventAsync()).Id;
        (await kit.CreateBudgetAsync(ev, "100000.00")).StatusCode.Should().Be(HttpStatusCode.Created);
        await kit.ItemAsync(ev, "Catering", 1m, "500.00");
        await kit.ItemAsync(ev, "Venue", 1m, "500.00");
        var evaluation = (await kit.BudgetAsync(ev))["evaluation"]!;
        evaluation["results"]!.AsArray().Should().Contain(r => r!["ruleCode"]!.GetValue<string>() == "CATERING_CAP" && !r["passed"]!.GetValue<bool>());
        evaluation["hasBlockingFailures"]!.GetValue<bool>().Should().BeTrue();

        var id = rule["id"]!.GetValue<Guid>();
        var deactivated = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/budget-rules/{id}", new
        {
            name = "Catering at most 10%", ruleType = "CategoryShareMax", parameters = new { category = "Catering", maxPercent = 10 },
            severity = "Blocking", isActive = false,
        }, admin);
        deactivated.StatusCode.Should().Be(HttpStatusCode.OK, await deactivated.Content.ReadAsStringAsync());
        (await kit.BudgetAsync(ev))["evaluation"]!["results"]!.AsArray().Should().NotContain(r => r!["ruleCode"]!.GetValue<string>() == "CATERING_CAP");

        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/budget-rules", await kit.ApproverAsync()));
        list.AsArray().Should().Contain(r => r!["code"]!.GetValue<string>() == "CATERING_CAP" && !r["isActive"]!.GetValue<bool>(),
            "rules are deactivated, never deleted, and readers with budgets.read_any see them");
        (await kit.AuditAsync("budget_rule.changed", id)).Should().Be(1);
    }
}
