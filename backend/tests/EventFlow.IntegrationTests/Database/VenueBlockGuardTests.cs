using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Venues;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static EventFlow.IntegrationTests.Infrastructure.TestData;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 5: blocks and active reservations exclude each other (EF001/EF002), also under concurrency.</summary>
public class VenueBlockGuardTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private const int Iterations = 25;

    private IDatabaseErrorClassifier Classifier => fixture.Services.GetRequiredService<IDatabaseErrorClassifier>();

    [Fact]
    public async Task Reservation_inside_a_block_fails_with_EF001_venue_blocked()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using (var connection = await fixture.Owner.OpenConnectionAsync())
        {
            await InsertBlockAsync(connection, venue, At(10), At(12));
        }

        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                db.VenueReservations.Add(new VenueReservation
                {
                    VenueId = venue, EventId = ev, During = new TimeWindow(At(11, 9), At(11, 17)),
                    HoldExpiresAt = At(11), Currency = "LKR",
                });
                await db.SaveChangesAsync();
            }),
            "EF001");

        ((PostgresException)failure.InnerException!).ConstraintName.Should().Be("tg_venue_reservations_block_overlap");
        Classifier.Classify(failure).Should().Be(DatabaseErrorKind.VenueBlocked);
    }

    [Fact]
    public async Task Block_over_an_active_reservation_fails_with_EF002_venue_block_conflict()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();
        await InsertReservationAsync(connection, venue, ev, At(13, 10), At(13, 12));

        var failure = await ShouldFailWithAsync(
            () => InsertBlockAsync(connection, venue, At(13), At(14)), "EF002", "tg_venue_blocks_reservation_overlap");

        Classifier.Classify(failure).Should().Be(DatabaseErrorKind.VenueBlockConflict);
    }

    [Fact]
    public async Task Released_reservation_does_not_prevent_a_block_and_blocked_period_accepts_inactive_rows()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();

        await InsertReservationAsync(connection, venue, ev, At(15, 10), At(15, 12), "Released");
        await InsertBlockAsync(connection, venue, At(15), At(16));
        await InsertReservationAsync(connection, venue, ev, At(15, 13), At(15, 14), "Cancelled");
    }

    [Fact]
    public async Task Reactivating_a_reservation_inside_a_block_fails_with_EF001()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);
        await using var connection = await fixture.Owner.OpenConnectionAsync();
        await InsertReservationAsync(connection, venue, ev, At(17, 10), At(17, 12), "Released");
        await InsertBlockAsync(connection, venue, At(17), At(18));

        await ShouldFailWithAsync(
            () => ExecuteAsync(connection,
                $"UPDATE venue_reservations SET status = 'Held', hold_expires_at = now() WHERE venue_id = '{venue}'"),
            "EF001");
    }

    /// <summary>
    /// Without the advisory lock, the second transaction could not see the first one's uncommitted row and both
    /// would succeed. With it, the second waits, then sees the committed row and fails.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Concurrent_block_and_reservation_cannot_both_commit(bool reservationFirst)
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);

        for (var i = 0; i < Iterations; i++)
        {
            var day = 200 + i + (reservationFirst ? 0 : 100);
            await using var first = await fixture.Owner.OpenConnectionAsync();
            await using var second = await fixture.Owner.OpenConnectionAsync();

            await using var firstTx = await first.BeginTransactionAsync();
            if (reservationFirst)
            {
                await InsertReservationAsync(first, venue, ev, At(day, 10), At(day, 12), transaction: firstTx);
            }
            else
            {
                await InsertBlockAsync(first, venue, At(day), At(day + 1), firstTx);
            }

            // The second writer starts while the first transaction is still open and must wait for its lock.
            var secondAttempt = Task.Run(async () =>
            {
                await using var secondTx = await second.BeginTransactionAsync();
                if (reservationFirst)
                {
                    await InsertBlockAsync(second, venue, At(day), At(day + 1), secondTx);
                }
                else
                {
                    await InsertReservationAsync(second, venue, ev, At(day, 10), At(day, 12), transaction: secondTx);
                }

                await secondTx.CommitAsync();
            });

            await Task.Delay(50);
            secondAttempt.IsCompleted.Should().BeFalse("the second writer must be waiting for the per-venue lock");
            await firstTx.CommitAsync();

            await ShouldFailWithAsync(() => secondAttempt, reservationFirst ? "EF002" : "EF001");
        }
    }

    [Fact]
    public async Task Racing_block_and_reservation_exactly_one_wins()
    {
        var (venue, ev, _) = await CreateVenueAndEventAsync(fixture);

        for (var i = 0; i < Iterations; i++)
        {
            var day = 400 + i;
            await using var a = await fixture.Owner.OpenConnectionAsync();
            await using var b = await fixture.Owner.OpenConnectionAsync();
            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<string> Attempt(Func<Task> insert)
            {
                await go.Task;
                try
                {
                    await insert();
                    return "ok";
                }
                catch (PostgresException e)
                {
                    return e.SqlState;
                }
            }

            var reservation = Attempt(() => InsertReservationAsync(a, venue, ev, At(day, 10), At(day, 12)));
            var block = Attempt(() => InsertBlockAsync(b, venue, At(day), At(day + 1)));
            go.SetResult();
            var results = await Task.WhenAll(reservation, block);

            results.Count(r => r == "ok").Should().Be(1, $"iteration {i}");
            results.Single(r => r != "ok").Should().BeOneOf("EF001", "EF002");
        }
    }
}
