using System.Net;
using EventFlow.Domain.Inventory;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using EventFlow.Tests.Shared;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>
/// §8 test 2: the SQL sweep (<c>EquipmentStock.PeakAsync</c>) answers the exact peak for the same cases as the C# sweep,
/// including those where the conservative sum of overlapping allocations is higher. Expired holds and released rows never count.
/// </summary>
public class PeakDemandSqlTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const int Stock = 20;

    private readonly ResourceKit kit = new(fixture);

    public static TheoryData<string> Cases() => [.. PeakDemandCases.All.Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_sql_sweep_finds_the_exact_peak(string name)
    {
        var peakCase = PeakDemandCases.All.Single(c => c.Name == name);
        var origin = ResourceKit.Slot(40);
        var item = await kit.EquipmentAsync(Stock);
        var ev = await kit.UndatedEventAsync();
        foreach (var a in peakCase.Allocations)
        {
            await kit.InsertAllocationAsync(item, ev, origin.AddHours(a.FromHour), origin.AddHours(a.ToHour), a.Quantity);
        }

        // Noise that must not count: an expired hold and a released allocation over the whole window.
        await kit.InsertAllocationAsync(item, ev, origin.AddHours(peakCase.WindowFrom - 1), origin.AddHours(peakCase.WindowTo + 1), 7, expired: true);
        await kit.InsertAllocationAsync(item, ev, origin.AddHours(peakCase.WindowFrom - 1), origin.AddHours(peakCase.WindowTo + 1), 5, status: "Released");

        var from = origin.AddHours(peakCase.WindowFrom);
        var to = origin.AddHours(peakCase.WindowTo);
        var intervals = peakCase.Allocations.Select(a => new DemandInterval(origin.AddHours(a.FromHour), origin.AddHours(a.ToHour), a.Quantity, null)).ToList();
        PeakDemand.Peak(intervals, from, to).Should().Be(peakCase.Peak, "the C# sweep agrees with the case");

        var single = await kit.AvailabilityAsync(item, from, to, qty: Stock - peakCase.Peak);
        single["capacity"]!.GetValue<int>().Should().Be(Stock);
        single["peakDemand"]!.GetValue<int>().Should().Be(peakCase.Peak);
        single["available"]!.GetValue<int>().Should().Be(Stock - peakCase.Peak);
        single["fits"]!.GetValue<bool>().Should().BeTrue();
        single["segments"]!.AsArray().Select(s => s!["quantity"]!.GetValue<int>()).DefaultIfEmpty(0).Max().Should().Be(peakCase.Peak);

        var batch = await AuthApi.GetAsync(kit.Client,
            $"/api/v1/equipment/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}&items={item}:{Stock - peakCase.Peak + 1}",
            await kit.OrganizerAsync());
        batch.StatusCode.Should().Be(HttpStatusCode.OK, await batch.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(batch);
        json["fits"]!.GetValue<bool>().Should().BeFalse("one more than the exact availability does not fit");
        json["items"]![0]!["peakDemand"]!.GetValue<int>().Should().Be(peakCase.Peak);
    }

    [Fact]
    public async Task A_request_that_fits_under_the_exact_peak_is_allocated_even_when_the_conservative_sum_is_full()
    {
        // The brief's example: stock 10, 6 from 09:00 to 11:00 and 6 from 11:00 to 13:00; 4 more for 10:00–12:00 fit.
        var item = await kit.EquipmentAsync(10);
        var origin = ResourceKit.Slot(41);
        var other = await kit.UndatedEventAsync();
        await kit.InsertAllocationAsync(item, other, origin.AddHours(9), origin.AddHours(11), 6);
        await kit.InsertAllocationAsync(item, other, origin.AddHours(11), origin.AddHours(13), 6);

        var ev = await kit.UndatedEventAsync();
        (await kit.AllocatedAsync(ev, origin.AddHours(10), origin.AddHours(12), (item, 4))).Should().HaveCount(1);

        var full = await kit.AllocateAsync(await kit.UndatedEventAsync(), origin.AddHours(10), origin.AddHours(12), [(item, 1)]);
        await EventKit.ShouldBeProblemAsync(full, HttpStatusCode.Conflict, "insufficient-stock");
        var detail = (await EventKit.JsonAsync(full))["items"]![0]!;
        detail["peakDemand"]!.GetValue<int>().Should().Be(10);
        detail["available"]!.GetValue<int>().Should().Be(0);
        detail["fits"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public async Task Availability_shows_allocation_details_only_to_resource_readers()
    {
        var item = await kit.EquipmentAsync(5);
        var ev = await kit.UndatedEventAsync();
        var from = ResourceKit.Slot(42, 9);
        await kit.AllocatedAsync(ev, from, from.AddHours(3), (item, 2));

        var managerView = await kit.AvailabilityAsync(item, from.AddHours(-1), from.AddHours(4));
        managerView["detailed"]!.GetValue<bool>().Should().BeTrue();
        managerView["allocations"]![0]!["eventId"]!.GetValue<Guid>().Should().Be(ev);

        var organizerView = await kit.AvailabilityAsync(item, from.AddHours(-1), from.AddHours(4), token: await kit.OrganizerAsync());
        organizerView["detailed"]!.GetValue<bool>().Should().BeFalse();
        organizerView["allocations"]![0]!["quantity"]!.GetValue<int>().Should().Be(2);
        organizerView["allocations"]![0]!["eventId"].Should().BeNull();
        organizerView["allocations"]![0]!["allocationId"].Should().BeNull();

        (await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/{item}/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(from)}", await kit.OrganizerAsync()))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "the window must not be empty");
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddHours(1))}&items={item}:x",
            await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/equipment/availability?from={EventKit.Iso(from)}&to={EventKit.Iso(from.AddHours(1))}&items={Guid.NewGuid()}:1",
            await kit.OrganizerAsync())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
