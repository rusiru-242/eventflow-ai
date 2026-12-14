using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.IntegrationTests.Notifications;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>Phase 11: a change that creates or worsens a shortage notifies resource managers and affected organizers.</summary>
public class ShortageNotificationTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    private Task<long> MessagesAsync(Guid equipmentId) => fixture.Database.ScalarAsync<long>(
        $"SELECT count(*) FROM outbox_messages WHERE type = 'resource.shortage_detected' AND payload->>'equipmentId' = '{equipmentId}'");

    private async Task AdjustAsync(Guid item, int delta) =>
        (await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{item}/stock-adjustments", new { delta, reason = "count" }, await kit.ManagerAsync()))
            .StatusCode.Should().Be(HttpStatusCode.OK);

    private async Task<Guid> AllocationAsync(Guid item, int quantity, int day)
    {
        var from = ResourceKit.Slot(day, 9);
        return (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(4), (item, quantity)))[0];
    }

    [Fact]
    public async Task A_stock_cut_notifies_only_when_the_shortage_appears_or_grows_and_reaches_both_roles()
    {
        var item = await kit.EquipmentAsync(5);
        await AllocationAsync(item, 4, 40);

        await AdjustAsync(item, -1);
        (await MessagesAsync(item)).Should().Be(0, "4 of 4 is not short");
        await AdjustAsync(item, -2);
        (await MessagesAsync(item)).Should().Be(1);
        await AdjustAsync(item, 1);
        (await MessagesAsync(item)).Should().Be(1, "smaller is not worse");
        await AdjustAsync(item, -2);
        (await MessagesAsync(item)).Should().Be(2);

        await using var factory = new NotificationKit(fixture).FactoryWith(new TestEmailSender());
        await NotificationKit.RunDispatcherAsync(factory);
        foreach (var (user, link) in new[] { (EventKit.ResourceManager, "/admin/resources/shortages"), (EventKit.Organizer, "/organizer/events/") })
        {
            (await fixture.Database.ScalarAsync<long>(
                $"""
                 SELECT count(*) FROM notifications n JOIN users u ON u.id = n.user_id
                  WHERE n.type = 'resource.shortage_detected' AND u.email = '{user}' AND n.data->>'link' LIKE '{link}%'
                    AND n.data->>'equipmentId' = '{item}'
                 """)).Should().Be(2, user);
        }
    }

    [Fact]
    public async Task A_lost_movement_that_leaves_another_booking_short_notifies()
    {
        var item = await kit.EquipmentAsync(3);
        var now = await AllocationAsync(item, 2, 41);
        await AllocationAsync(item, 3, 42);
        (await kit.ConfirmAsync(now)).EnsureSuccessStatusCode();
        (await kit.MoveAsync(now, "CheckOut", 2)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await kit.MoveAsync(now, "Return", 1)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await MessagesAsync(item)).Should().Be(0);

        (await kit.MoveAsync(now, "Lost", 1)).StatusCode.Should().Be(HttpStatusCode.Created);

        (await MessagesAsync(item)).Should().Be(1);
    }

    [Fact]
    public async Task Retiring_a_unit_that_a_booking_needs_notifies()
    {
        var item = await kit.EquipmentAsync(2, serialized: true);
        await AllocationAsync(item, 2, 43);
        var units = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{item}/units", await kit.ManagerAsync()));
        var unit = units.AsArray()[0]!;

        var response = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-units/{unit["id"]}",
            new { serialNumber = unit["serialNumber"]!.GetValue<string>(), status = "Retired" }, await kit.ManagerAsync());

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await MessagesAsync(item)).Should().Be(1);
    }

    [Theory]
    [InlineData("Maintenance")]
    [InlineData("Retired")]
    public async Task Taking_a_needed_unit_out_of_service_by_hand_notifies(string status)
    {
        var item = await kit.EquipmentAsync(2, serialized: true);
        await AllocationAsync(item, 2, status == "Maintenance" ? 44 : 45);
        var units = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{item}/units", await kit.ManagerAsync()));
        var unit = units.AsArray()[0]!;

        var response = await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/equipment-units/{unit["id"]}",
            new { serialNumber = unit["serialNumber"]!.GetValue<string>(), status }, await kit.ManagerAsync());

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await MessagesAsync(item)).Should().Be(1);
    }

    [Fact]
    public async Task A_damaged_unit_that_another_booking_needs_notifies()
    {
        var item = await kit.EquipmentAsync(2, serialized: true);
        var now = await AllocationAsync(item, 1, 46);
        await AllocationAsync(item, 2, 47);
        (await kit.ConfirmAsync(now)).EnsureSuccessStatusCode();
        var units = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{item}/units", await kit.ManagerAsync()));
        var unit = units.AsArray()[0]!["id"]!.GetValue<Guid>();
        (await kit.MoveAsync(now, "CheckOut", 1, unit)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await MessagesAsync(item)).Should().Be(0);

        (await kit.MoveAsync(now, "Damaged", 1, unit)).StatusCode.Should().Be(HttpStatusCode.Created);

        (await MessagesAsync(item)).Should().Be(1);
    }
}
