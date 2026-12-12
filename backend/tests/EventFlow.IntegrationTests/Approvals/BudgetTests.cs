using System.Globalization;
using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 tests 1–2: budget CRUD, server-side rounding that matches PostgreSQL, removal, access and suggestions.</summary>
public class BudgetTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Budget_crud_computes_amounts_like_PostgreSQL_round()
    {
        var ev = (await kit.Venues.DraftEventAsync()).Id;
        var created = await kit.CreateBudgetAsync(ev, "50000.00");
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var budget = await EventKit.JsonAsync(created);
        budget["currency"]!.GetValue<string>().Should().Be("LKR");
        budget["status"]!.GetValue<string>().Should().Be("Draft");
        await EventKit.ShouldBeProblemAsync(await kit.CreateBudgetAsync(ev, "1.00"), HttpStatusCode.Conflict, "budget-exists");

        // Ties that banker's rounding would get wrong: the database CHECK accepts every one of them.
        (decimal Quantity, string UnitCost, string Expected)[] cases =
        [
            (1m, "0.13", "0.13"), (0.5m, "0.25", "0.13"), (0.5m, "0.05", "0.03"), (2.5m, "0.01", "0.03"), (12.5m, "1999.99", "24999.88"),
            (1.5m, "0.03", "0.05"), (3m, "33.33", "99.99"),
        ];
        foreach (var (quantity, unitCost, expected) in cases)
        {
            var item = await kit.ItemAsync(ev, "Catering", quantity, unitCost);
            item["amount"]!.GetValue<string>().Should().Be(expected, $"{quantity} × {unitCost}");
            var id = item["id"]!.GetValue<Guid>();
            (await kit.CountAsync($"SELECT count(*) FROM budget_items WHERE id = '{id}' AND amount = round(quantity * unit_cost, 2)"))
                .Should().Be(1);
        }

        (await kit.AddItemAsync(ev, "Catering", 1.255m, "1.00")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "quantity has 2 decimals");
        (await kit.AddItemAsync(ev, "Catering", 1m, "1.001")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "money has 2 decimals");

        // Update needs If-Match; the amount is recomputed.
        var line = await kit.ItemAsync(ev, "Venue", 2m, "100.00");
        var lineId = line["id"]!.GetValue<Guid>();
        var url = $"/api/v1/events/{ev}/budget/items/{lineId}";
        var body = new { category = "Venue", description = "Hall", quantity = 3m, unitCost = "100.00" };
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, url, body, await kit.OrganizerAsync(), null)).StatusCode
            .Should().Be(HttpStatusCode.PreconditionRequired);
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, url, body, await kit.OrganizerAsync(), "\"1\"")).StatusCode
            .Should().Be(HttpStatusCode.PreconditionFailed);
        var updated = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, url, body, await kit.OrganizerAsync(), $"\"{line["version"]}\"");
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(updated))["amount"]!.GetValue<string>().Should().Be("300.00");

        // The limit: If-Match on the budget's ETag.
        var get = await kit.GetBudgetAsync(ev);
        var etag = get.Headers.ETag!.Tag;
        var limit = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{ev}/budget", new { totalLimit = "60000.00" },
            await kit.OrganizerAsync(), etag);
        limit.StatusCode.Should().Be(HttpStatusCode.OK, await limit.Content.ReadAsStringAsync());
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/events/{ev}/budget", new { totalLimit = "1.00" },
            await kit.OrganizerAsync(), etag)).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);

        // Remove: kept for the record, no longer counted.
        var before = await kit.BudgetAsync(ev);
        var remove = await kit.Events.SendWithIfMatchAsync(HttpMethod.Delete, url, null, await kit.OrganizerAsync(), null);
        remove.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await kit.BudgetAsync(ev);
        Decimal(after["planned"]).Should().Be(Decimal(before["planned"]) - 300m);
        after["items"]!.AsArray().Should().NotContain(i => i!["id"]!.GetValue<Guid>() == lineId);
        (await kit.CountAsync($"SELECT count(*) FROM budget_items WHERE id = '{lineId}' AND removed_at IS NOT NULL AND removed_by IS NOT NULL"))
            .Should().Be(1);
        (await kit.AuditAsync("budget.item_removed", lineId)).Should().Be(1);
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Delete, url, null, await kit.OrganizerAsync(), null)).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        after["categories"]!.AsArray().Should().HaveCount(6);
        after["evaluation"]!["results"]!.AsArray().Should().NotBeEmpty();
    }

    [Fact]
    public async Task Readers_read_owners_write_and_other_organizers_see_nothing()
    {
        var ev = (await kit.Venues.DraftEventAsync()).Id;
        (await kit.CreateBudgetAsync(ev, "1000.00")).StatusCode.Should().Be(HttpStatusCode.Created);

        (await kit.GetBudgetAsync(ev, await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.OK, "approvers hold budgets.read_any");
        (await kit.GetBudgetAsync(ev, await kit.AdminAsync())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.AddItemAsync(ev, "Other", 1m, "1.00", await kit.AdminAsync())).StatusCode.Should().Be(HttpStatusCode.Created);

        var other = await kit.Events.NewOrganizerAsync();
        (await kit.GetBudgetAsync(ev, other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kit.AddItemAsync(ev, "Other", 1m, "1.00", other.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kit.GetBudgetAsync((await kit.Venues.DraftEventAsync()).Id)).StatusCode.Should().Be(HttpStatusCode.NotFound, "no budget yet");
    }

    [Fact]
    public async Task Expenses_need_a_scheduled_event()
    {
        var ev = (await kit.Venues.DraftEventAsync()).Id;
        (await kit.CreateBudgetAsync(ev, "1000.00")).StatusCode.Should().Be(HttpStatusCode.Created);
        await EventKit.ShouldBeProblemAsync(await kit.ExpenseAsync(ev, "10.00"), HttpStatusCode.Conflict, "expenses-not-allowed");
        (await kit.ExpenseAsync(ev, "10.00", token: await kit.ApproverAsync())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Accepted_suggestions_are_snapshots_and_reaccepting_updates_the_line()
    {
        var prepared = await kit.PreparedEventAsync(withBudget: false);
        (await kit.CreateBudgetAsync(prepared.EventId, "100000.00")).StatusCode.Should().Be(HttpStatusCode.Created);
        var suggestions = (await kit.SuggestionsAsync(prepared.EventId))["items"]!.AsArray();
        suggestions.Should().HaveCount(2);
        var venueKey = $"reservation:{prepared.ReservationId}";
        var equipmentKey = $"allocation:{prepared.AllocationIds[0]}";
        suggestions.Select(s => s!["key"]!.GetValue<string>()).Should().BeEquivalentTo(venueKey, equipmentKey);
        await EventKit.ShouldBeProblemAsync(await kit.AcceptAsync(prepared.EventId, ["allocation:nope"]), HttpStatusCode.BadRequest, "validation");

        (await kit.AcceptAsync(prepared.EventId, [venueKey, equipmentKey])).StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await kit.BudgetAsync(prepared.EventId);
        var planned = accepted["planned"]!.GetValue<string>();
        var equipmentLine = accepted["items"]!.AsArray().Single(i => i!["sourceRef"]?.GetValue<string>() == equipmentKey)!;
        equipmentLine["unitCost"]!.GetValue<string>().Should().Be("2000.00");
        equipmentLine["source"]!.GetValue<string>().Should().Be("Manual");

        // Rates change: the budget does not.
        await fixture.Database.ExecuteAsync($"UPDATE equipment SET daily_rate = 3500 WHERE id = '{prepared.EquipmentId}'");
        await fixture.Database.ExecuteAsync($"UPDATE venues SET hourly_rate = 9999 WHERE id = '{prepared.VenueId}'");
        (await kit.BudgetAsync(prepared.EventId))["planned"]!.GetValue<string>().Should().Be(planned);

        var fresh = (await kit.SuggestionsAsync(prepared.EventId))["items"]!.AsArray();
        var equipmentSuggestion = fresh.Single(s => s!["key"]!.GetValue<string>() == equipmentKey)!;
        equipmentSuggestion["unitCost"]!.GetValue<string>().Should().Be("3500.00");
        equipmentSuggestion["upToDate"]!.GetValue<bool>().Should().BeFalse();
        equipmentSuggestion["existingItemId"]!.GetValue<Guid>().Should().Be(equipmentLine["id"]!.GetValue<Guid>());
        fresh.Single(s => s!["key"]!.GetValue<string>() == venueKey)!["upToDate"]!.GetValue<bool>()
            .Should().BeTrue("the reservation price is itself a snapshot taken when the venue was held");

        // Accepting again updates the same line while the budget is Draft.
        (await kit.AcceptAsync(prepared.EventId, [equipmentKey])).StatusCode.Should().Be(HttpStatusCode.OK);
        var reaccepted = await kit.BudgetAsync(prepared.EventId);
        reaccepted["items"]!.AsArray().Where(i => i!["sourceRef"]?.GetValue<string>() == equipmentKey).Should().ContainSingle()
            .Which!["unitCost"]!.GetValue<string>().Should().Be("3500.00");
        (await kit.CountAsync($"SELECT count(*) FROM budget_items WHERE source_ref = '{equipmentKey}'")).Should().Be(1);
    }

    private static decimal Decimal(System.Text.Json.Nodes.JsonNode? node) =>
        decimal.Parse(node!.GetValue<string>(), CultureInfo.InvariantCulture);
}
