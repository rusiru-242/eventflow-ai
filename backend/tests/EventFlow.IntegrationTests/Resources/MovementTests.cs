using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Npgsql;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>§8 test 8: check-out, return, damage and loss against an allocation, for counted and serialized items.</summary>
public class MovementTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task Counted_items_move_within_the_allocation_and_losses_reduce_stock()
    {
        var item = await kit.EquipmentAsync(10);
        var from = ResourceKit.Slot(20, 9);
        var allocation = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(4), (item, 5)))[0];

        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "CheckOut"), HttpStatusCode.Conflict, "invalid-state");
        (await kit.ConfirmAsync(allocation)).EnsureSuccessStatusCode();

        var checkedOut = await kit.MoveAsync(allocation, "CheckOut", 4);
        checkedOut.StatusCode.Should().Be(HttpStatusCode.Created, await checkedOut.Content.ReadAsStringAsync());
        var summary = (await EventKit.JsonAsync(checkedOut))["summary"]!;
        summary["checkedOut"]!.GetValue<int>().Should().Be(4);
        summary["outstanding"]!.GetValue<int>().Should().Be(4);

        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "CheckOut", 2), HttpStatusCode.Conflict, "movement-exceeds-allocation");
        await EventKit.ShouldBeProblemAsync(await kit.ReleaseAsync(allocation), HttpStatusCode.Conflict, "equipment-outstanding");

        (await kit.MoveAsync(allocation, "Return", 2)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await kit.MoveAsync(allocation, "Damaged", 1)).StatusCode.Should().Be(HttpStatusCode.Created);
        var lost = await kit.MoveAsync(allocation, "Lost", 1);
        lost.StatusCode.Should().Be(HttpStatusCode.Created);
        (await EventKit.JsonAsync(lost))["summary"]!["outstanding"]!.GetValue<int>().Should().Be(0);
        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "Return", 1), HttpStatusCode.Conflict, "movement-exceeds-allocation");

        (await kit.GetEquipmentAsync(item))["totalQuantity"]!.GetValue<int>().Should().Be(9, "a lost unit leaves the stock");

        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/allocations/{allocation}/movements", await kit.ManagerAsync()));
        list["movements"]!.AsArray().Select(m => m!["type"]!.GetValue<string>()).Should().Equal("CheckOut", "Return", "Damaged", "Lost");
        list["summary"]!["allocated"]!.GetValue<int>().Should().Be(5);
        list["summary"]!["lost"]!.GetValue<int>().Should().Be(1);

        (await kit.ReleaseAsync(allocation)).StatusCode.Should().Be(HttpStatusCode.OK, "nothing is outstanding any more");
        (await kit.MoveAsync(allocation, "CheckOut", 1)).StatusCode.Should().Be(HttpStatusCode.Conflict, "released allocations cannot check out");

        (await kit.MoveAsync(allocation, "Return", 1, token: await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/allocations/{allocation}/movements", await kit.OrganizerAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Serialized_units_move_one_at_a_time_and_change_status()
    {
        var item = await kit.EquipmentAsync(3, serialized: true);
        var units = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{item}/units", await kit.ManagerAsync()));
        var unitIds = units.AsArray().Select(u => u!["id"]!.GetValue<Guid>()).ToList();
        var from = ResourceKit.Slot(21, 9);
        var allocation = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(4), (item, 2)))[0];
        (await kit.ConfirmAsync(allocation)).EnsureSuccessStatusCode();

        (await kit.MoveAsync(allocation, "CheckOut", 1)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a serialized item needs a unit");
        (await kit.MoveAsync(allocation, "CheckOut", 2, unitIds[0])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "Return", 1, unitIds[0]), HttpStatusCode.Conflict, "unit-not-checked-out");

        var out0 = await kit.MoveAsync(allocation, "CheckOut", 1, unitIds[0]);
        out0.StatusCode.Should().Be(HttpStatusCode.Created, await out0.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(out0))["movement"]!["serialNumber"]!.GetValue<string>().Should().StartWith("SN-");
        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "CheckOut", 1, unitIds[0]), HttpStatusCode.Conflict, "unit-not-available");
        (await kit.MoveAsync(allocation, "CheckOut", 1, unitIds[1])).StatusCode.Should().Be(HttpStatusCode.Created);
        await EventKit.ShouldBeProblemAsync(await kit.MoveAsync(allocation, "CheckOut", 1, unitIds[2]), HttpStatusCode.Conflict, "movement-exceeds-allocation");

        var counts = (await kit.GetEquipmentAsync(item))["units"]!;
        counts["inUse"]!.GetValue<int>().Should().Be(2);
        counts["available"]!.GetValue<int>().Should().Be(1);

        (await kit.MoveAsync(allocation, "Return", 1, unitIds[0])).StatusCode.Should().Be(HttpStatusCode.Created);
        (await kit.MoveAsync(allocation, "Damaged", 1, unitIds[1])).StatusCode.Should().Be(HttpStatusCode.Created);

        var item_ = await kit.GetEquipmentAsync(item);
        item_["units"]!["available"]!.GetValue<int>().Should().Be(2);
        item_["units"]!["maintenance"]!.GetValue<int>().Should().Be(1);
        item_["capacity"]!.GetValue<int>().Should().Be(2, "a damaged unit goes to maintenance and stops counting");
        item_["totalQuantity"]!.GetValue<int>().Should().Be(3);

        var other = await kit.EquipmentAsync(1, serialized: true);
        var foreignUnit = (await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{other}/units", await kit.ManagerAsync())))
            .AsArray()[0]!["id"]!.GetValue<Guid>();
        (await kit.MoveAsync(allocation, "CheckOut", 1, foreignUnit)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_movement_ledger_is_append_only()
    {
        var item = await kit.EquipmentAsync(2);
        var from = ResourceKit.Slot(22, 9);
        var allocation = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 1)))[0];
        (await kit.ConfirmAsync(allocation)).EnsureSuccessStatusCode();
        (await kit.MoveAsync(allocation, "CheckOut")).EnsureSuccessStatusCode();

        var update = () => fixture.Database.ExecuteAsync($"UPDATE resource_movements SET quantity = 2 WHERE allocation_id = '{allocation}'");
        (await update.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("EF003");
        var delete = () => fixture.Database.ExecuteAsync($"DELETE FROM resource_movements WHERE allocation_id = '{allocation}'");
        (await delete.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("EF003");
    }
}
