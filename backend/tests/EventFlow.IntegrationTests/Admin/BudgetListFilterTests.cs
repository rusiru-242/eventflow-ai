using System.Net;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Ai;
using EventFlow.IntegrationTests.Approvals;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Admin;

/// <summary>GET /budgets pages in SQL; the over-limit filter is a SQL sum and must agree with the rule engine's own arithmetic.</summary>
public class BudgetListFilterTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task The_over_limit_filter_and_paging_agree_with_the_budgets_themselves()
    {
        var organizer = await kit.OrganizerAsync();
        var over = await kit.Venues.DraftEventAsync(organizer, TimeSpan.FromDays(910), expectedAttendance: 50);
        var under = await kit.Venues.DraftEventAsync(organizer, TimeSpan.FromDays(912), expectedAttendance: 50);
        (await kit.CreateBudgetAsync(over.Id, "1000.00", organizer)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await kit.CreateBudgetAsync(under.Id, "5000.00", organizer)).StatusCode.Should().Be(HttpStatusCode.Created);
        await kit.ItemAsync(over.Id, "Marketing", 1, "1500.00", organizer);
        await kit.ItemAsync(under.Id, "Marketing", 1, "100.00", organizer);
        var approver = await kit.Events.TokenAsync(EventKit.Approver);

        async Task<JsonNode> ListAsync(string query) =>
            JsonNode.Parse(await (await AuthApi.GetAsync(kit.Client, "/api/v1/budgets" + query, approver)).Content.ReadAsStringAsync())!;

        var overList = await ListAsync("?overLimit=true&pageSize=100");
        var overIds = overList["items"]!.AsArray().Select(i => i!["eventId"]!.GetValue<Guid>()).ToList();
        overIds.Should().Contain(over.Id).And.NotContain(under.Id);
        overList["items"]!.AsArray().Should().OnlyContain(i => i!["overLimit"]!.GetValue<bool>());

        var underList = await ListAsync("?overLimit=false&pageSize=100");
        var underIds = underList["items"]!.AsArray().Select(i => i!["eventId"]!.GetValue<Guid>()).ToList();
        underIds.Should().Contain(under.Id).And.NotContain(over.Id);
        underList["items"]!.AsArray().Should().OnlyContain(i => !i!["overLimit"]!.GetValue<bool>());

        // Paging: the total counts every budget, a page holds at most pageSize, and the pages do not overlap.
        var all = await ListAsync("?pageSize=100");
        var total = all["totalCount"]!.GetValue<int>();
        total.Should().Be(overList["totalCount"]!.GetValue<int>() + underList["totalCount"]!.GetValue<int>());
        var first = await ListAsync("?pageSize=1&page=1");
        var second = await ListAsync("?pageSize=1&page=2");
        first["items"]!.AsArray().Should().HaveCount(1);
        second["items"]!.AsArray().Should().HaveCount(1);
        first["items"]![0]!["budgetId"]!.GetValue<Guid>().Should().NotBe(second["items"]![0]!["budgetId"]!.GetValue<Guid>());
        first["totalCount"]!.GetValue<int>().Should().Be(total);

        // The rule-engine filter still works (it evaluates in memory).
        var blocking = await ListAsync("?hasBlockingFailures=true&pageSize=100");
        blocking["items"]!.AsArray().Should().OnlyContain(i => i!["hasBlockingFailures"]!.GetValue<bool>());
    }
}
