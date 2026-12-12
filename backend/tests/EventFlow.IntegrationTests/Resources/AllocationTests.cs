using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>§8 tests 4–7 and 9: all-or-nothing holds, window rules, the allocation lifecycle, event cascades and shortages.</summary>
public class AllocationTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task A_multi_item_hold_creates_one_held_allocation_per_item_with_a_cost_estimate()
    {
        var projector = await kit.EquipmentAsync(5, dailyRate: "1500.00");
        var speaker = await kit.EquipmentAsync(8, dailyRate: "250.50");
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(10, 2); // 02:00–06:00 UTC: one calendar day in Colombo and in UTC
        var key = Guid.NewGuid().ToString();

        var response = await kit.AllocateAsync(ev, from, from.AddHours(4), [(projector, 2), (speaker, 4)], key: key);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(response);
        var allocations = json["allocations"]!.AsArray();
        allocations.Should().HaveCount(2);
        allocations.Select(a => a!["status"]!.GetValue<string>()).Should().AllBe("Held");
        allocations.Should().OnlyContain(a => a!["holdExpiresAt"]!.GetValue<DateTime>() > DateTime.UtcNow.AddHours(71));
        allocations[0]!["cost"]!["amount"]!.GetValue<string>().Should().Be("3000.00");
        allocations[0]!["cost"]!["days"]!.GetValue<int>().Should().Be(1);
        allocations[1]!["cost"]!["amount"]!.GetValue<string>().Should().Be("1002.00");
        json["totalCost"]!.GetValue<string>().Should().Be("4002.00");

        // The same key replays the same answer and creates nothing more.
        var replay = await kit.AllocateAsync(ev, from, from.AddHours(4), [(projector, 2), (speaker, 4)], key: key);
        replay.StatusCode.Should().Be(HttpStatusCode.Created);
        (await EventKit.JsonAsync(replay))["allocations"]![0]!["id"]!.GetValue<Guid>().Should().Be(allocations[0]!["id"]!.GetValue<Guid>());
        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{ev}'")).Should().Be(2);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox_messages WHERE type = 'allocation.held' AND payload::text LIKE '%{ev}%'")).Should().Be(2);

        var list = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{ev}/allocations", await kit.OrganizerAsync()));
        list.AsArray().Should().HaveCount(2);

        // Without a key the request is refused.
        var noKey = await AuthApi.PostAsync(kit.Client, $"/api/v1/events/{ev}/allocations",
            new { items = new[] { new { equipmentId = projector, quantity = 1 } }, from = EventKit.Iso(from), to = EventKit.Iso(from.AddHours(1)) },
            await kit.OrganizerAsync());
        await EventKit.ShouldBeProblemAsync(noKey, HttpStatusCode.BadRequest, "idempotency-key-required");
    }

    [Fact]
    public async Task A_request_is_all_or_nothing_and_reports_every_item()
    {
        var plenty = await kit.EquipmentAsync(10);
        var scarce = await kit.EquipmentAsync(2);
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(11, 9);

        var response = await kit.AllocateAsync(ev, from, from.AddHours(2), [(plenty, 3), (scarce, 3)]);
        await EventKit.ShouldBeProblemAsync(response, HttpStatusCode.Conflict, "insufficient-stock");
        var items = (await EventKit.JsonAsync(response))["items"]!.AsArray();
        items.Should().HaveCount(2);
        items.Single(i => i!["equipmentId"]!.GetValue<Guid>() == plenty)!["fits"]!.GetValue<bool>().Should().BeTrue();
        var short_ = items.Single(i => i!["equipmentId"]!.GetValue<Guid>() == scarce)!;
        short_["fits"]!.GetValue<bool>().Should().BeFalse();
        short_["available"]!.GetValue<int>().Should().Be(2);

        (await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM resource_allocations WHERE event_id = '{ev}'")).Should().Be(0);
        (await kit.AvailabilityAsync(plenty, from, from.AddHours(2)))["peakDemand"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task Windows_and_requests_are_validated()
    {
        var item = await kit.EquipmentAsync(3);
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(12, 9);

        (await kit.AllocateAsync(ev, DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(2), [(item, 1)])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.AllocateAsync(ev, from, from, [(item, 1)])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.AllocateAsync(ev, from, from.AddHours(1), [(item, 0)])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.AllocateAsync(ev, from, from.AddHours(1), [(item, 1), (item, 1)])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.AllocateAsync(ev, from, from.AddHours(1), [])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await EventKit.ShouldBeProblemAsync(await kit.AllocateAsync(ev, from, from.AddHours(1), [(Guid.NewGuid(), 1)]), HttpStatusCode.NotFound, "not-found");

        // A dated event: the allocation must cover its start and end.
        var dated = await kit.Venues.DraftEventAsync(startsIn: TimeSpan.FromDays(20), duration: TimeSpan.FromHours(3));
        await EventKit.ShouldBeProblemAsync(
            await kit.AllocateAsync(dated.Id, dated.StartsAt.AddHours(1), dated.EndsAt, [(item, 1)]),
            HttpStatusCode.UnprocessableEntity, "window-does-not-cover-event");
        (await kit.AllocateAsync(dated.Id, dated.StartsAt.AddHours(-1), dated.EndsAt.AddHours(1), [(item, 1)]))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // With a venue reservation the allocation must lie within it.
        var venue = (await kit.Venues.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var reserved = await kit.UndatedEventAsync();
        (await kit.Venues.HoldAsync(reserved, venue, from, from.AddHours(6))).StatusCode.Should().Be(HttpStatusCode.Created);
        await EventKit.ShouldBeProblemAsync(
            await kit.AllocateAsync(reserved, from.AddHours(-1), from.AddHours(2), [(item, 1)]),
            HttpStatusCode.UnprocessableEntity, "window-outside-reservation");
        (await kit.AllocateAsync(reserved, from.AddHours(1), from.AddHours(5), [(item, 1)])).StatusCode.Should().Be(HttpStatusCode.Created);

        // Inactive equipment, someone else's event, a cancelled event.
        var manager = await kit.ManagerAsync();
        var category = await kit.CategoryAsync();
        var inactive = (await EventKit.JsonAsync(await AuthApi.PostAsync(kit.Client, "/api/v1/equipment",
            ResourceKit.EquipmentBody(category, isActive: false, initialQuantity: 5), manager)))["id"]!.GetValue<Guid>();
        await EventKit.ShouldBeProblemAsync(await kit.AllocateAsync(ev, from, from.AddHours(1), [(inactive, 1)]), HttpStatusCode.Conflict, "equipment-inactive");

        var (_, otherToken, _) = await kit.Events.NewOrganizerAsync();
        (await kit.AllocateAsync(ev, from, from.AddHours(1), [(item, 1)], token: otherToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{ev}/allocations", otherToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var cancelled = await kit.UndatedEventAsync();
        (await kit.Events.TransitionAsync(cancelled, "Cancelled", await kit.OrganizerAsync(), "Called off")).EnsureSuccessStatusCode();
        await EventKit.ShouldBeProblemAsync(await kit.AllocateAsync(cancelled, from, from.AddHours(1), [(item, 1)]), HttpStatusCode.Conflict, "event-not-reservable");
    }

    [Fact]
    public async Task Holds_are_confirmed_extended_and_released_and_expired_holds_cannot_be_confirmed()
    {
        var item = await kit.EquipmentAsync(4);
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(13, 9);
        var ids = await kit.AllocatedAsync(ev, from, from.AddHours(2), (item, 1));
        var organizer = await kit.OrganizerAsync();

        (await kit.ConfirmAsync(ids[0], organizer)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "organizers cannot confirm");

        var later = DateTime.UtcNow.AddDays(5);
        var extended = await AuthApi.PostAsync(kit.Client, $"/api/v1/allocations/{ids[0]}/extend-hold", new { holdExpiresAt = EventKit.Iso(later) }, await kit.ManagerAsync());
        extended.StatusCode.Should().Be(HttpStatusCode.OK, await extended.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(extended))["holdExpiresAt"]!.GetValue<DateTime>().Should().BeCloseTo(later, TimeSpan.FromSeconds(1));
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/allocations/{ids[0]}/extend-hold", new { holdExpiresAt = EventKit.Iso(DateTime.UtcNow.AddDays(30)) }, await kit.ManagerAsync()),
            HttpStatusCode.UnprocessableEntity, "hold-extension-limit");

        var confirmed = await kit.ConfirmAsync(ids[0]);
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(confirmed);
        json["status"]!.GetValue<string>().Should().Be("Confirmed");
        json["confirmedBy"]!.GetValue<Guid>().Should().NotBeEmpty();
        await EventKit.ShouldBeProblemAsync(await kit.ConfirmAsync(ids[0]), HttpStatusCode.Conflict, "invalid-state");
        await EventKit.ShouldBeProblemAsync(
            await AuthApi.PostAsync(kit.Client, $"/api/v1/allocations/{ids[0]}/extend-hold", new { holdExpiresAt = EventKit.Iso(later.AddDays(1)) }, await kit.ManagerAsync()),
            HttpStatusCode.Conflict, "invalid-state");

        // The organizer releases their own allocation; another organizer gets 404.
        var (_, otherToken, _) = await kit.Events.NewOrganizerAsync();
        (await kit.ReleaseAsync(ids[0], otherToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var released = await kit.ReleaseAsync(ids[0], organizer, "Plans changed");
        released.StatusCode.Should().Be(HttpStatusCode.OK, await released.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(released))["status"]!.GetValue<string>().Should().Be("Released");
        await EventKit.ShouldBeProblemAsync(await kit.ReleaseAsync(ids[0]), HttpStatusCode.Conflict, "invalid-state");

        // An expired hold no longer counts, cannot be confirmed, and is released by the next request for the item.
        var expiring = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 4)))[0];
        await kit.ExpireAsync(expiring);
        await EventKit.ShouldBeProblemAsync(await kit.ConfirmAsync(expiring), HttpStatusCode.Conflict, "hold-expired");
        (await kit.AvailabilityAsync(item, from, from.AddHours(2)))["peakDemand"]!.GetValue<int>().Should().Be(0);
        await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 4));
        (await kit.StatusAsync(expiring)).Should().Be("Released");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE entity_id = '{expiring}' AND action = 'allocation.expired'")).Should().Be(1);
    }

    [Fact]
    public async Task Cancelling_or_deleting_the_event_releases_its_allocations()
    {
        var item = await kit.EquipmentAsync(6);
        var organizer = await kit.OrganizerAsync();
        var from = ResourceKit.Slot(14, 9);

        var cancelled = await kit.UndatedEventAsync();
        var held = await kit.AllocatedAsync(cancelled, from, from.AddHours(2), (item, 2));
        await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 1)); // another event's hold stays
        (await kit.Events.TransitionAsync(cancelled, "Cancelled", organizer, "Called off")).EnsureSuccessStatusCode();
        (await kit.StatusAsync(held[0])).Should().Be("Released");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox_messages WHERE type = 'allocation.released' AND payload::text LIKE '%{held[0]}%' AND payload::text LIKE '%event_cancelled%'"))
            .Should().Be(1);

        var deleted = await kit.UndatedEventAsync();
        var confirmed = await kit.AllocatedAsync(deleted, from, from.AddHours(2), (item, 3));
        (await kit.ConfirmAsync(confirmed[0])).EnsureSuccessStatusCode();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/events/{deleted}", null, organizer)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await kit.StatusAsync(confirmed[0])).Should().Be("Released");
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_logs WHERE entity_id = '{confirmed[0]}' AND action = 'allocation.released' AND changes::text LIKE '%event_deleted%'"))
            .Should().Be(1);

        (await kit.AvailabilityAsync(item, from, from.AddHours(2)))["peakDemand"]!.GetValue<int>().Should().Be(1, "only the other event's hold remains");
    }

    [Fact]
    public async Task A_stock_reduction_below_demand_is_allowed_warns_and_appears_in_the_shortage_report()
    {
        var item = await kit.EquipmentAsync(10);
        var manager = await kit.ManagerAsync();
        var from = ResourceKit.Slot(15, 9);
        var first = await kit.UndatedEventAsync();
        var second = await kit.UndatedEventAsync();
        var a = (await kit.AllocatedAsync(first, from, from.AddHours(4), (item, 6)))[0];
        var b = (await kit.AllocatedAsync(second, from.AddHours(2), from.AddHours(6), (item, 4)))[0];
        (await kit.ConfirmAsync(a)).EnsureSuccessStatusCode();

        var reduced = await AuthApi.PostAsync(kit.Client, $"/api/v1/equipment/{item}/stock-adjustments", new { delta = -3, reason = "Damaged in storage" }, manager);
        reduced.StatusCode.Should().Be(HttpStatusCode.OK, await reduced.Content.ReadAsStringAsync());
        var warnings = (await EventKit.JsonAsync(reduced))["warnings"]!.AsArray();
        warnings.Should().ContainSingle();
        warnings[0]!["from"]!.GetValue<DateTime>().Should().Be(from.AddHours(2));
        warnings[0]!["to"]!.GetValue<DateTime>().Should().Be(from.AddHours(4));
        warnings[0]!["demand"]!.GetValue<int>().Should().Be(10);
        warnings[0]!["capacity"]!.GetValue<int>().Should().Be(7);
        warnings[0]!["shortfall"]!.GetValue<int>().Should().Be(3);

        var report = await AuthApi.GetAsync(kit.Client,
            $"/api/v1/resources/shortages?from={EventKit.Iso(from.AddDays(-1))}&to={EventKit.Iso(from.AddDays(1))}", manager);
        report.StatusCode.Should().Be(HttpStatusCode.OK, await report.Content.ReadAsStringAsync());
        var entry = (await EventKit.JsonAsync(report))["items"]!.AsArray().Single(i => i!["equipmentId"]!.GetValue<Guid>() == item)!;
        entry["capacity"]!.GetValue<int>().Should().Be(7);
        var segment = entry["segments"]!.AsArray().Should().ContainSingle().Subject!;
        segment["shortfall"]!.GetValue<int>().Should().Be(3);
        segment["allocations"]!.AsArray().Select(x => x!["allocationId"]!.GetValue<Guid>()).Should().BeEquivalentTo([a, b]);

        // New holds see no room in the short window; the report is for resource readers only and bounded.
        await EventKit.ShouldBeProblemAsync(await kit.AllocateAsync(await kit.UndatedEventAsync(), from.AddHours(3), from.AddHours(4), [(item, 1)]),
            HttpStatusCode.Conflict, "insufficient-stock");
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/resources/shortages?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddDays(1))}", await kit.OrganizerAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/resources/shortages?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddDays(200))}", manager))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Releasing one allocation clears the shortage.
        (await kit.ReleaseAsync(b)).EnsureSuccessStatusCode();
        var after = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/resources/shortages?from={EventKit.Iso(from.AddDays(-1))}&to={EventKit.Iso(from.AddDays(1))}", manager));
        after["items"]!.AsArray().Should().NotContain(i => i!["equipmentId"]!.GetValue<Guid>() == item);
    }

    [Fact]
    public async Task The_allocation_calendar_lists_by_item_window_and_status_for_resource_readers()
    {
        var item = await kit.EquipmentAsync(5);
        var from = ResourceKit.Slot(16, 9);
        var first = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 1)))[0];
        var second = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from.AddDays(2), from.AddDays(2).AddHours(2), (item, 2)))[0];
        (await kit.ConfirmAsync(second)).EnsureSuccessStatusCode();

        var manager = await kit.ManagerAsync();
        var all = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/allocations?equipmentId={item}", manager));
        all["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().Equal(first, second);
        all["items"]![0]!["eventTitle"]!.GetValue<string>().Should().NotBeNullOrEmpty();

        var window = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/allocations?equipmentId={item}&from={EventKit.Iso(from.AddDays(1))}&to={EventKit.Iso(from.AddDays(3))}", manager));
        window["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().Equal(second);

        var confirmedOnly = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/allocations?equipmentId={item}&status=Confirmed", manager));
        confirmedOnly["totalCount"]!.GetValue<int>().Should().Be(1);

        (await AuthApi.GetAsync(kit.Client, "/api/v1/allocations", await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/allocations?from={EventKit.Iso(from)}", manager)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
