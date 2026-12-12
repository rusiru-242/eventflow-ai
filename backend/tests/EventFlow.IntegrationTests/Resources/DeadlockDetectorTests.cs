using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>
/// The deadlock checks in <see cref="AllocationConcurrencyTests"/> are only worth something if they can fail: two
/// transactions taking two locks in opposite orders must show up in both detectors. Its own class, so its own database.
/// </summary>
public class DeadlockDetectorTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task A_deliberate_deadlock_is_seen_by_the_interceptor_and_the_statistics()
    {
        var before = await kit.SettledDeadlocksAsync();
        var seen = kit.DeadlockedCommands();
        using var bothHoldFirstLock = new Barrier(2);

        var outcomes = await Task.WhenAll(
            Task.Run(() => LockAsync(1001, 1002, bothHoldFirstLock)),
            Task.Run(() => LockAsync(1002, 1001, bothHoldFirstLock)));

        outcomes.Count(failed => failed).Should().Be(1, "PostgreSQL aborts one of the two transactions");
        kit.DeadlockedCommands().Should().BeGreaterThan(seen);
        (await kit.SettledDeadlocksAsync()).Should().BeGreaterThan(before);
    }

    /// <summary>Takes <paramref name="first"/>, waits until the other transaction holds its first lock, then takes <paramref name="second"/>. True if it was the deadlock victim.</summary>
    private async Task<bool> LockAsync(long first, long second, Barrier barrier)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({first})");
        barrier.SignalAndWait(TimeSpan.FromSeconds(30));
        try
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({second})");
            await transaction.CommitAsync();
            return false;
        }
        catch (Exception ex) when (ex.ToString().Contains("40P01", StringComparison.Ordinal))
        {
            return true;
        }
    }
}
