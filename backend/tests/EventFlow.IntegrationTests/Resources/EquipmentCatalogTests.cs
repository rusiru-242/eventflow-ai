using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>§8 test 1: categories, items, SKUs, units and serial numbers, stock adjustments and the soft-delete guard.</summary>
public class EquipmentCatalogTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task Categories_can_be_created_renamed_and_deleted_while_unused()
    {
        var manager = await kit.ManagerAsync();
        var name = $"Lighting {Guid.NewGuid():N}"[..20];
        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment-categories", new { name }, manager);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await EventKit.JsonAsync(created))["id"]!.GetValue<Guid>();

        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, "/api/v1/equipment-categories", new { name = $" {name} " }, manager),
            HttpStatusCode.Conflict, "duplicate-name");

        var renamed = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-categories/{id}", new { name = name + " 2" }, manager);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EventKit.JsonAsync(renamed))["name"]!.GetValue<string>().Should().Be(name + " 2");

        await kit.EquipmentAsync(categoryId: id);
        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/equipment-categories", await kit.OrganizerAsync()));
        list.AsArray().Single(c => c!["id"]!.GetValue<Guid>() == id)!["equipmentCount"]!.GetValue<int>().Should().Be(1);

        await EventKit.ShouldBeProblemAsync(
            await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/equipment-categories/{id}", null, manager),
            HttpStatusCode.Conflict, "category-in-use");

        var unused = await kit.CategoryAsync();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/equipment-categories/{unused}", null, manager))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Items_get_a_suggested_sku_and_skus_are_unique_ignoring_case()
    {
        var manager = await kit.ManagerAsync();
        var category = await kit.CategoryAsync();

        var suggested = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment",
            ResourceKit.EquipmentBody(category, name: "Wireless microphone", initialQuantity: 4), manager);
        suggested.StatusCode.Should().Be(HttpStatusCode.Created, await suggested.Content.ReadAsStringAsync());
        var item = await EventKit.JsonAsync(suggested);
        item["sku"]!.GetValue<string>().Should().MatchRegex("^WIRELE-[0-9A-F]{6}$");
        item["totalQuantity"]!.GetValue<int>().Should().Be(4);
        item["capacity"]!.GetValue<int>().Should().Be(4);
        item["dailyRate"]!.GetValue<string>().Should().Be("1000.00");
        suggested.Headers.Location!.ToString().Should().EndWith(item["id"]!.GetValue<Guid>().ToString());

        var sku = $"cam-{Guid.NewGuid():N}"[..16];
        (await AuthApi.PostAsync(kit.Client, "/api/v1/equipment", ResourceKit.EquipmentBody(category, sku: sku, initialQuantity: 1), manager))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, "/api/v1/equipment", ResourceKit.EquipmentBody(category, sku: sku.ToUpperInvariant(), initialQuantity: 1), manager),
            HttpStatusCode.Conflict, "duplicate-sku");

        var invalid = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment",
            ResourceKit.EquipmentBody(category, sku: "no spaces", dailyRate: "12.345", initialQuantity: -1), manager);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await EventKit.JsonAsync(invalid))["errors"]!.AsObject().Select(e => e.Key.ToLowerInvariant()).ToList();
        errors.Should().Contain(["sku", "dailyrate", "initialquantity"]);

        var serializedWithStock = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment",
            ResourceKit.EquipmentBody(category, serialized: true, initialQuantity: 3), manager);
        serializedWithStock.StatusCode.Should().Be(HttpStatusCode.BadRequest, "a serialized item's stock is its units");
    }

    [Fact]
    public async Task Updates_need_if_match_and_cannot_change_the_serialized_flag()
    {
        var manager = await kit.ManagerAsync();
        var category = await kit.CategoryAsync();
        var id = await kit.EquipmentAsync(stock: 3, categoryId: category);
        var get = await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{id}", manager);
        var etag = get.Headers.ETag!.Tag;
        var sku = (await EventKit.JsonAsync(get))["sku"]!.GetValue<string>();

        var body = ResourceKit.EquipmentBody(category, name: "Renamed projector", sku: sku, dailyRate: "2500.50");
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/equipment/{id}", body, manager, null))
            .StatusCode.Should().Be((HttpStatusCode)428);

        var updated = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/equipment/{id}", body, manager, etag);
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(updated);
        json["name"]!.GetValue<string>().Should().Be("Renamed projector");
        json["dailyRate"]!.GetValue<string>().Should().Be("2500.50");
        json["totalQuantity"]!.GetValue<int>().Should().Be(3, "PUT does not change stock");

        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/equipment/{id}", body, manager, etag))
            .StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);

        var fresh = updated.Headers.ETag!.Tag;
        await EventKit.ShouldBeProblemAsync(
            await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/equipment/{id}",
                ResourceKit.EquipmentBody(category, sku: sku, serialized: true), manager, fresh),
            HttpStatusCode.UnprocessableEntity, "equipment-not-serialized");

        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/equipment/{id}",
                ResourceKit.EquipmentBody(category, sku: sku, initialQuantity: 9), manager, fresh))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "stock changes through stock adjustments");
    }

    [Fact]
    public async Task Serial_numbers_are_unique_per_item_and_only_available_or_in_use_units_count()
    {
        var manager = await kit.ManagerAsync();
        var first = await kit.EquipmentAsync(stock: 2, serialized: true);
        var second = await kit.EquipmentAsync(stock: 0, serialized: true);

        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{first}/units", new { serialNumber = "SN-000" }, manager),
            HttpStatusCode.Conflict, "duplicate-serial-number");
        var reused = await kit.UnitAsync(second, "SN-000");
        reused.Should().NotBeEmpty("another item may use the same serial number");

        var item = await kit.GetEquipmentAsync(first);
        item["totalQuantity"]!.GetValue<int>().Should().Be(2);
        item["capacity"]!.GetValue<int>().Should().Be(2);

        var units = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{first}/units", manager));
        var unitId = units.AsArray()[0]!["id"]!.GetValue<Guid>();
        var serial = units.AsArray()[0]!["serialNumber"]!.GetValue<string>();
        var maintenance = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-units/{unitId}",
            new { serialNumber = serial, status = "Maintenance" }, manager);
        maintenance.StatusCode.Should().Be(HttpStatusCode.OK, await maintenance.Content.ReadAsStringAsync());

        item = await kit.GetEquipmentAsync(first);
        item["totalQuantity"]!.GetValue<int>().Should().Be(2, "a unit in maintenance is still owned");
        item["capacity"]!.GetValue<int>().Should().Be(1, "but cannot be allocated");
        item["units"]!["maintenance"]!.GetValue<int>().Should().Be(1);

        await EventKit.ShouldBeProblemAsync(
            await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-units/{unitId}",
                new { serialNumber = serial, status = "InUse" }, manager),
            HttpStatusCode.Conflict, "invalid-unit-status");

        (await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-units/{unitId}",
            new { serialNumber = serial, status = "Retired" }, manager)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kit.GetEquipmentAsync(first))["totalQuantity"]!.GetValue<int>().Should().Be(1, "retired units leave the stock");

        var plain = await kit.EquipmentAsync(stock: 1);
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{plain}/units", new { serialNumber = "X-1" }, manager),
            HttpStatusCode.UnprocessableEntity, "equipment-not-serialized");
    }

    [Fact]
    public async Task Stock_adjustments_change_non_serialized_stock_and_never_go_below_zero()
    {
        var manager = await kit.ManagerAsync();
        var id = await kit.EquipmentAsync(stock: 5);

        var added = await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{id}/stock-adjustments", new { delta = 3, reason = "Purchase" }, manager);
        added.StatusCode.Should().Be(HttpStatusCode.OK, await added.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(added);
        json["equipment"]!["totalQuantity"]!.GetValue<int>().Should().Be(8);
        json["delta"]!.GetValue<int>().Should().Be(3);
        json["warnings"]!.AsArray().Should().BeEmpty();

        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{id}/stock-adjustments", new { delta = -9, reason = "Write-off" }, manager),
            HttpStatusCode.Conflict, "stock-below-zero");
        (await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{id}/stock-adjustments", new { delta = 0, reason = "Nothing" }, manager))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{id}/stock-adjustments", new { delta = -1, reason = "" }, manager))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a reason is required");

        var serialized = await kit.EquipmentAsync(stock: 1, serialized: true);
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{serialized}/stock-adjustments", new { delta = 1, reason = "Purchase" }, manager),
            HttpStatusCode.UnprocessableEntity, "equipment-serialized");

        var audits = await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE entity_id = '{id}' AND action = 'equipment.stock_adjusted'");
        audits.Should().Be(1);
    }

    [Fact]
    public async Task An_item_with_future_allocations_cannot_be_deleted_and_a_deleted_sku_is_free_again()
    {
        var manager = await kit.ManagerAsync();
        var category = await kit.CategoryAsync();
        var sku = $"DEL-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment", ResourceKit.EquipmentBody(category, sku: sku, initialQuantity: 2), manager);
        var id = (await EventKit.JsonAsync(created))["id"]!.GetValue<Guid>();
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(5, 10);
        var allocation = (await kit.AllocatedAsync(ev, from, from.AddHours(4), (id, 1)))[0];

        var blocked = await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/equipment/{id}", null, manager);
        await EventKit.ShouldBeProblemAsync(blocked, HttpStatusCode.Conflict, "equipment-in-use");
        (await EventKit.JsonAsync(blocked))["activeAllocations"]!.GetValue<int>().Should().Be(1);

        (await kit.ReleaseAsync(allocation)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/equipment/{id}", null, manager)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{id}", manager)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var again = await AuthApi.PostAsync(kit.Client, "/api/v1/equipment", ResourceKit.EquipmentBody(category, sku: sku, initialQuantity: 1), manager);
        again.StatusCode.Should().Be(HttpStatusCode.Created, "the deleted item's SKU is free again");

        // A deleted item cannot be allocated, and the allocation it had keeps its history.
        await EventKit.ShouldBeProblemAsync(await kit.AllocateAsync(ev, from, from.AddHours(4), [(id, 1)]), HttpStatusCode.NotFound, "not-found");
        (await kit.StatusAsync(allocation)).Should().Be("Released");
    }

    [Fact]
    public async Task The_list_filters_searches_sorts_and_pages()
    {
        var organizer = await kit.OrganizerAsync();
        var category = await kit.CategoryAsync();
        var manager = await kit.ManagerAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        foreach (var (name, rate) in new[] { ($"Alpha {tag}", "300.00"), ($"Bravo {tag}", "100.00"), ($"Charlie {tag}", "200.00") })
        {
            (await AuthApi.PostAsync(kit.Client, "/api/v1/equipment", ResourceKit.EquipmentBody(category, name: name, dailyRate: rate, initialQuantity: 1), manager))
                .StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var page = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/equipment?category={category}&q={tag}&sort=dailyRate:desc&pageSize=2", organizer));
        page["totalCount"]!.GetValue<int>().Should().Be(3);
        page["totalPages"]!.GetValue<int>().Should().Be(2);
        page["items"]!.AsArray().Select(i => i!["dailyRate"]!.GetValue<string>()).Should().Equal("300.00", "200.00");

        (await AuthApi.GetAsync(kit.Client, "/api/v1/equipment?sort=secret", organizer)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
