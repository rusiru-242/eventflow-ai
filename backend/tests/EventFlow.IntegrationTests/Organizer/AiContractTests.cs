using System.Net;
using System.Text.Json;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Organizer;

/// <summary>
/// Phase 10 A2: AI API contract v1. Planning requests are really stored (versions, audit) without starting anything;
/// the other AI endpoints answer 501 ai-not-enabled after authorization; the frozen shapes stay as ADR 0004 lists them.
/// </summary>
public class AiContractTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly EventKit kit = new(fixture);

    private static object Body(string objectives = "A jazz evening for about 120 guests", string? budgetLimit = "250000.00", string? currency = null) => new
    {
        objectives,
        requirements = new
        {
            expectedAttendance = 120,
            preferredWindow = new { from = "2027-06-01T12:00:00Z", to = "2027-06-03T18:00:00Z" },
            durationHours = 4.5m,
            format = "Hybrid",
            requiredVenueFeatures = new[] { "Stage", "Projector" },
            equipmentWishes = new[] { new { categoryOrItem = "Wireless microphones", quantity = 4 } },
            budgetLimit,
            currency,
            notes = "Step-free access please.",
        },
    };

    [Fact]
    public async Task A_planning_request_is_saved_as_a_new_version_and_nothing_else_happens()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var ev = await kit.CreateEventAsync(organizer);
        var eventId = ev["id"]!.GetValue<Guid>();
        var url = $"/api/v1/events/{eventId}/planning-requests";

        var first = await AuthApi.PostAsync(kit.Client, url, Body(), organizer);
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        var saved = await EventKit.JsonAsync(first);
        saved["aiStatus"]!.GetValue<string>().Should().Be("not-enabled");
        saved["workflowId"].Should().BeNull();
        var request = saved["eventRequest"]!;
        request["version"]!.GetValue<int>().Should().Be(1);
        request["objectives"]!.GetValue<string>().Should().Be("A jazz evening for about 120 guests");
        var requirements = request["requirements"]!;
        requirements["expectedAttendance"]!.GetValue<int>().Should().Be(120);
        requirements["format"]!.GetValue<string>().Should().Be("Hybrid");
        requirements["durationHours"]!.GetValue<decimal>().Should().Be(4.5m);
        requirements["preferredWindow"]!["from"]!.GetValue<string>().Should().Be("2027-06-01T12:00:00Z");
        requirements["budgetLimit"]!.GetValue<string>().Should().Be("250000.00");
        requirements["currency"]!.GetValue<string>().Should().Be("LKR", "the platform currency by default");
        requirements["equipmentWishes"]![0]!["quantity"]!.GetValue<int>().Should().Be(4);
        requirements["requiredVenueFeatures"]!.AsArray().Select(f => f!.GetValue<string>()).Should().Equal("Stage", "Projector");

        var second = await AuthApi.PostAsync(kit.Client, url, Body("Revised: 150 guests", budgetLimit: null), organizer);
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await EventKit.JsonAsync(second))["eventRequest"]!["version"]!.GetValue<int>().Should().Be(2);

        var versions = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, url, organizer));
        versions.AsArray().Select(v => v!["version"]!.GetValue<int>()).Should().Equal(2, 1);
        versions[0]!["requirements"]!["budgetLimit"].Should().BeNull();

        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM event_requests WHERE event_id = '{eventId}'")).Should().Be(2);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM audit_logs WHERE action = 'planning.request_saved' AND entity_id = '{eventId}'"))
            .Should().Be(2);
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM ai_workflows WHERE event_id = '{eventId}'")).Should().Be(0, "no workflow until Phase 13");
        (await fixture.Database.ScalarAsync<string>($"SELECT status FROM events WHERE id = '{eventId}'")).Should().Be("Draft");
    }

    [Fact]
    public async Task Planning_requests_are_validated_and_only_for_the_events_own_organizer_in_a_plannable_status()
    {
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var eventId = (await kit.CreateEventAsync(organizer))["id"]!.GetValue<Guid>();
        var url = $"/api/v1/events/{eventId}/planning-requests";

        var invalid = await AuthApi.PostAsync(kit.Client, url, new
        {
            objectives = "",
            requirements = new
            {
                expectedAttendance = 0, durationHours = 100m, format = "InPerson",
                preferredWindow = new { from = "2027-06-01T12:00:00Z", to = "2027-06-01T14:00:00Z" },
                equipmentWishes = new[] { new { categoryOrItem = "", quantity = 0 } }, budgetLimit = "12.345",
            },
        }, organizer);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await EventKit.JsonAsync(invalid))["errors"]!.AsObject().Select(e => e.Key).ToList();
        errors.Should().Contain(["objectives", "requirements.expectedAttendance", "requirements.preferredWindow", "requirements.budgetLimit"]);

        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(kit.Client, url, Body(currency: "USD"), organizer),
            (HttpStatusCode)422, "currency-not-allowed");

        // Someone else's event looks missing, the admin included: planning.submit_own has no "any" form.
        var other = await kit.NewOrganizerAsync();
        (await AuthApi.PostAsync(kit.Client, url, Body(), other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(kit.Client, url, Body(), await kit.TokenAsync(EventKit.Admin))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.PostAsync(kit.Client, url, Body(), await kit.TokenAsync(EventKit.Attendee))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (published, _) = await kit.PublishedEventAsync();
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{published}/planning-requests", Body(), organizer),
            HttpStatusCode.Conflict, "invalid-state");
    }

    [Theory]
    [InlineData("GET", "ai/workflows/{0}")]
    [InlineData("GET", "ai/workflows/{0}/steps")]
    [InlineData("GET", "proposals/{0}")]
    [InlineData("GET", "proposals/{0}/validation")]
    public async Task The_other_ai_endpoints_answer_501_ai_not_enabled(string method, string route)
    {
        var url = "/api/v1/" + string.Format(System.Globalization.CultureInfo.InvariantCulture, route, Guid.NewGuid());
        var response = await AuthApi.SendAsync(kit.Client, new HttpMethod(method), url, null, await kit.TokenAsync(EventKit.Organizer));
        await EventKit.ShouldBeProblemAsync(response, HttpStatusCode.NotImplemented, "ai-not-enabled");
        (await AuthApi.SendAsync(kit.Client, new HttpMethod(method), url, null, await kit.TokenAsync(EventKit.Attendee)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "authorization runs before the 501");
    }

    [Fact]
    public async Task Executing_a_proposal_needs_an_idempotency_key_and_answers_501()
    {
        var url = $"/api/v1/proposals/{Guid.NewGuid()}/execute";
        var token = await kit.TokenAsync(EventKit.Organizer);
        await EventKit.ShouldBeProblemAsync(await AuthApi.PostAsync(kit.Client, url, new { proposalVersion = 1 }, token),
            HttpStatusCode.BadRequest, "idempotency-key-required");
        await EventKit.ShouldBeProblemAsync(await kit.PostIdempotentAsync(url, new { proposalVersion = 1 }, token, Guid.NewGuid().ToString()),
            HttpStatusCode.NotImplemented, "ai-not-enabled");
    }

    /// <summary>ADR 0004 freezes these shapes: changing one must be a deliberate, reviewed change of this list and the ADR.</summary>
    [Theory]
    [InlineData("ProposalV1", "id,eventId,workflowId,version,schemaVersion,status,requirements,venueOptions,resourcePlan,costEstimate,risks,requiredApprovals,complianceFlags,createdAt")]
    [InlineData("VenueOption", "venueId,rank,window,fitReasons,conflicts,priceEstimate,currency")]
    [InlineData("ResourcePlanLine", "equipmentId,quantity,window,alternatives,shortage")]
    [InlineData("ProposalCostEstimate", "lines,total,currency")]
    [InlineData("ProposalCostLine", "category,description,amount")]
    [InlineData("RequirementsSummary", "expectedAttendance,preferredWindow,durationHours,format,requiredVenueFeatures,budgetLimit,currency,summary")]
    [InlineData("PlanningRequirementsInput", "expectedAttendance,preferredWindow,durationHours,format,requiredVenueFeatures,equipmentWishes,budgetLimit,currency,notes")]
    [InlineData("PlanningRequestResult", "eventRequest,aiStatus,workflowId")]
    [InlineData("AiWorkflowResponse", "id,eventId,eventRequestId,status,createdAt,startedAt,finishedAt,error,proposalId")]
    [InlineData("AiWorkflowStepResponse", "id,workflowId,stepKey,agent,status,startedAt,finishedAt,summary,error")]
    [InlineData("ProposalValidationResponse", "proposalId,proposalVersion,valid,results,validatedAt")]
    [InlineData("ProposalExecutionResponse", "proposalId,status,eventId,eventStatus,executedAt")]
    public void The_contract_v1_shapes_are_frozen(string schema, string properties)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoPaths.File("backend", "src", "EventFlow.Api", "openapi", "v1.json")));
        var actual = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schema).GetProperty("properties")
            .EnumerateObject().Select(p => p.Name);
        actual.Should().BeEquivalentTo(properties.Split(','));
    }
}
