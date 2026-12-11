using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Venues;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static EventFlow.IntegrationTests.Infrastructure.TestData;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 3: venue reservations cannot overlap (ex_venue_reservations_no_overlap), blocks cannot overlap.</summary>
public class VenueReservationTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static VenueReservation Reservation(Guid venueId, Guid eventId, DateTime start, DateTime end) => new()
    {
        VenueId = venueId,
        EventId = eventId,
        During = new TimeWindow(start, end),
        Status = BookingStatus.Held,
        HoldExpiresAt = start,
        Currency = "LKR",
    };

    [Fact]
    public async Task Overlapping_active_reservation_is_rejected_and_classified_as_venue_conflict()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await fixture.WithDbAsync(async db =>
        {
            db.VenueReservations.Add(Reservation(venue, ev, At(1, 10), At(1, 12)));
            await db.SaveChangesAsync();
        });

        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                db.VenueReservations.Add(Reservation(venue, ev, At(1, 11), At(1, 13)));
                await db.SaveChangesAsync();
            }),
            "23P01");

        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure)
            .Should().Be(DatabaseErrorKind.VenueConflict);
    }

    [Fact]
    public async Task Back_to_back_reservations_are_allowed_because_ranges_are_half_open()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();

        await InsertReservationAsync(connection, venue, ev, At(2, 10), At(2, 12));
        await InsertReservationAsync(connection, venue, ev, At(2, 12), At(2, 14));
        await InsertReservationAsync(connection, venue, ev, At(2, 8), At(2, 10));
    }

    [Theory]
    [InlineData("Released")]
    [InlineData("Cancelled")]
    public async Task Inactive_reservations_do_not_block(string inactiveStatus)
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();

        await InsertReservationAsync(connection, venue, ev, At(3, 10), At(3, 12), inactiveStatus);
        await InsertReservationAsync(connection, venue, ev, At(3, 10), At(3, 12));
        await InsertReservationAsync(connection, venue, ev, At(3, 11), At(3, 13), inactiveStatus);
    }

    [Fact]
    public async Task Same_period_at_another_venue_is_allowed()
    {
        var (venueA, eventA, _) = await CreateVenueAndEventAsync(fixture);
        var (venueB, eventB, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();

        await InsertReservationAsync(connection, venueA, eventA, At(4, 10), At(4, 12));
        await InsertReservationAsync(connection, venueB, eventB, At(4, 10), At(4, 12));
    }

    [Fact]
    public async Task Overlapping_blocks_are_rejected()
    {
        var (venue, _, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();
        await InsertBlockAsync(connection, venue, At(5), At(6));

        await ShouldFailWithAsync(
            () => InsertBlockAsync(connection, venue, At(5, 12), At(7)), "23P01", "ex_venue_blocks_no_overlap");
    }

    [Fact]
    public async Task Unbounded_or_closed_ranges_are_rejected_by_the_bounded_check()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);

        foreach (var range in new[] { "'[2031-02-01,2031-02-02]'", "'[2031-02-01,)'", "'empty'" })
        {
            await ShouldFailWithAsync(
                () => fixture.ExecuteAsync(
                    $"INSERT INTO venue_reservations (id, venue_id, event_id, during, status, hold_expires_at, price, currency) " +
                    $"VALUES (gen_random_uuid(), '{venue}', '{ev}', {range}::tstzrange, 'Held', now(), 0, 'LKR')"),
                "23514",
                "ck_venue_reservations_during_bounded");
        }
    }
}

/// <summary>Group 4: under real parallelism exactly one of N overlapping reservations wins, every time.</summary>
public class ReservationConcurrencyTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private const int Iterations = 25;

    [Theory]
    [InlineData(2)]
    [InlineData(20)]
    public async Task Exactly_one_of_N_parallel_overlapping_reservations_succeeds(int parallel)
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);

        for (var i = 0; i < Iterations; i++)
        {
            var start = At(100 + i, 10);

            // Open every connection first, then release all inserts at once.
            var connections = await Task.WhenAll(Enumerable.Range(0, parallel).Select(_ => fixture.Owner.OpenConnectionAsync().AsTask()));
            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var attempts = connections.Select(async (connection, n) =>
            {
                await go.Task;
                try
                {
                    // Every attempt overlaps every other one (all contain [start+1h, start+2h)).
                    await InsertReservationAsync(connection, venue, ev, start.AddMinutes(n), start.AddHours(2).AddMinutes(n));
                    return "ok";
                }
                catch (Npgsql.PostgresException e)
                {
                    return e.SqlState;
                }
            }).ToList();

            go.SetResult();
            var results = await Task.WhenAll(attempts);
            foreach (var connection in connections)
            {
                await connection.DisposeAsync();
            }

            results.Count(r => r == "ok").Should().Be(1, $"iteration {i}");
            results.Where(r => r != "ok").Should().AllBe("23P01");
        }

        (await fixture.ScalarAsync<long>($"SELECT count(*) FROM venue_reservations WHERE venue_id = '{venue}'"))
            .Should().Be(Iterations);
    }
}
