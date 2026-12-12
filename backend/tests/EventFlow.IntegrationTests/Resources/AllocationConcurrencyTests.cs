using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>
/// §8 test 3: parallel holds never oversell, and the global lock order (event → venues → equipment → rows) leaves no
/// room for deadlocks. The retrying execution strategy would silently retry a deadlock, so each test checks two
/// detectors: a command interceptor that counts SQLSTATE 40P01 failures and PostgreSQL's <c>pg_stat_database.deadlocks</c>.
/// <see cref="DeadlockDetectorTests"/> shows that both detectors see a real deadlock.
/// </summary>
public class AllocationConcurrencyTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const int Rounds = 10;

    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task Twenty_parallel_single_unit_holds_against_stock_ten_give_exactly_ten()
    {
        const int parallel = 20;
        var events = new List<Guid>();
        for (var i = 0; i < parallel * Rounds; i++)
        {
            events.Add(await kit.UndatedEventAsync());
        }

        var token = await kit.OrganizerAsync();
        var before = await kit.SettledDeadlocksAsync();
        var seen = kit.DeadlockedCommands();
        for (var round = 0; round < Rounds; round++)
        {
            var item = await kit.EquipmentAsync(10);
            var from = ResourceKit.Slot(50 + round, 9);
            var responses = await Task.WhenAll(events.Skip(round * parallel).Take(parallel)
                .Select(e => kit.AllocateAsync(e, from, from.AddHours(3), [(item, 1)], token)));

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(10, $"round {round}");
            foreach (var failure in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            {
                await EventKit.ShouldBeProblemAsync(failure, HttpStatusCode.Conflict, "insufficient-stock");
            }

            (await ActiveQuantityAsync(item)).Should().Be(10, $"round {round}");
        }

        kit.DeadlockedCommands().Should().Be(seen);
        (await kit.SettledDeadlocksAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Multi_item_requests_in_opposite_orders_do_not_deadlock_or_oversell()
    {
        const int parallel = 12;
        var token = await kit.OrganizerAsync();
        var before = await kit.SettledDeadlocksAsync();
        var seen = kit.DeadlockedCommands();
        for (var round = 0; round < Rounds; round++)
        {
            var a = await kit.EquipmentAsync(5);
            var b = await kit.EquipmentAsync(5);
            var c = await kit.EquipmentAsync(5);
            var events = new List<Guid>();
            for (var i = 0; i < parallel; i++)
            {
                events.Add(await kit.UndatedEventAsync());
            }

            var from = ResourceKit.Slot(70 + round, 9);
            (Guid, int)[][] orders = [[(a, 1), (b, 1), (c, 1)], [(c, 1), (b, 1), (a, 1)], [(b, 1), (a, 1), (c, 1)]];
            var responses = await Task.WhenAll(events.Select((e, i) => kit.AllocateAsync(e, from, from.AddHours(2), orders[i % orders.Length], token)));

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(5, $"round {round}");
            foreach (var failure in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            {
                await EventKit.ShouldBeProblemAsync(failure, HttpStatusCode.Conflict, "insufficient-stock");
            }

            foreach (var item in new[] { a, b, c })
            {
                (await ActiveQuantityAsync(item)).Should().Be(5, $"round {round}");
            }
        }

        kit.DeadlockedCommands().Should().Be(seen);
        (await kit.SettledDeadlocksAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Venue_holds_allocations_confirmations_and_cancellation_for_one_event_in_parallel_do_not_deadlock()
    {
        var token = await kit.OrganizerAsync();
        var manager = await kit.ManagerAsync();
        var before = await kit.SettledDeadlocksAsync();
        var seen = kit.DeadlockedCommands();
        for (var round = 0; round < Rounds; round++)
        {
            var venue = (await kit.Venues.CreateVenueAsync())["id"]!.GetValue<Guid>();
            var a = await kit.EquipmentAsync(10);
            var b = await kit.EquipmentAsync(10);
            var ev = await kit.UndatedEventAsync();
            var from = ResourceKit.Slot(90 + round, 8);
            var to = from.AddHours(8);

            // A held allocation of another event on the same items, to be confirmed in parallel.
            var neighbour = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, to, (b, 1), (a, 1))).ToList();

            // Phase 1: the venue hold, two allocations in opposite item orders and two confirmations at once.
            var phase1 = await Task.WhenAll(
                kit.Venues.HoldAsync(ev, venue, from, to, token),
                kit.AllocateAsync(ev, from.AddHours(1), to.AddHours(-1), [(a, 2), (b, 2)], token),
                kit.AllocateAsync(ev, from.AddHours(2), to.AddHours(-2), [(b, 1), (a, 1)], token),
                kit.ConfirmAsync(neighbour[0], manager),
                kit.ConfirmAsync(neighbour[1], manager));
            foreach (var response in phase1)
            {
                response.IsSuccessStatusCode.Should().BeTrue($"round {round}: {await response.Content.ReadAsStringAsync()}");
            }

            // Phase 2: cancelling the event races a further allocation for it and a release of the neighbour's allocation.
            var phase2 = await Task.WhenAll(
                kit.Events.TransitionAsync(ev, "Cancelled", token, "Called off"),
                kit.AllocateAsync(ev, from.AddHours(1), to.AddHours(-1), [(b, 1), (a, 1)], token),
                kit.ReleaseAsync(neighbour[0], manager));
            phase2[0].StatusCode.Should().Be(HttpStatusCode.OK, await phase2[0].Content.ReadAsStringAsync());
            phase2[2].StatusCode.Should().Be(HttpStatusCode.OK, await phase2[2].Content.ReadAsStringAsync());
            if (phase2[1].StatusCode != HttpStatusCode.Created)
            {
                await EventKit.ShouldBeProblemAsync(phase2[1], HttpStatusCode.Conflict, "event-not-reservable");
            }

            (await fixture.Database.ScalarAsync<long>(
                $"SELECT count(*) FROM resource_allocations WHERE event_id = '{ev}' AND status IN ('Held', 'Confirmed')"))
                .Should().Be(0, $"round {round}: the cancellation released every allocation, including one that won the race");
            (await fixture.Database.ScalarAsync<long>(
                $"SELECT count(*) FROM venue_reservations WHERE event_id = '{ev}' AND status IN ('Held', 'Confirmed')")).Should().Be(0);
            (await ActiveQuantityAsync(a)).Should().Be(1, "only the neighbour's confirmed allocation of a is left");
        }

        kit.DeadlockedCommands().Should().Be(seen);
        (await kit.SettledDeadlocksAsync()).Should().Be(before);
    }

    private async Task<long> ActiveQuantityAsync(Guid item) =>
        await fixture.Database.ScalarAsync<long>(
            $"""
             SELECT coalesce(sum(quantity), 0) FROM resource_allocations
              WHERE equipment_id = '{item}' AND (status = 'Confirmed' OR (status = 'Held' AND hold_expires_at > now()))
             """);
}
