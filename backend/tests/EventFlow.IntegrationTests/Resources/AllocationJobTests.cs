using System.Net;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Resources;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Resources;

/// <summary>§8 test 6: the allocation hold-expiry job, once and with two API instances (plus direct ledger calls and new holds) at once.</summary>
public class AllocationJobTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ResourceKit kit = new(fixture);

    [Fact]
    public async Task The_job_releases_expired_holds_once_and_leaves_live_holds_and_confirmed_allocations()
    {
        var item = await kit.EquipmentAsync(10);
        var from = ResourceKit.Slot(30, 9);
        var expired = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 3)))[0];
        var live = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 3)))[0];
        var confirmed = (await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 3)))[0];
        (await kit.ConfirmAsync(confirmed)).EnsureSuccessStatusCode();
        await kit.ExpireAsync(expired);

        var summary = await RunAsync(fixture.Factory);
        summary.Skipped.Should().BeFalse();
        summary.Processed.Should().BeGreaterThanOrEqualTo(1);

        (await kit.StatusAsync(expired)).Should().Be("Released");
        (await kit.StatusAsync(live)).Should().Be("Held");
        (await kit.StatusAsync(confirmed)).Should().Be("Confirmed");
        (await AuditCountAsync(expired)).Should().Be(1);
        (await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox_messages WHERE type = 'allocation.expired' AND payload::text LIKE '%{expired}%'")).Should().Be(1);

        await RunAsync(fixture.Factory);
        (await AuditCountAsync(expired)).Should().Be(1, "a second run finds nothing more for that hold");
    }

    [Fact]
    public async Task Two_instances_the_ledger_and_new_holds_release_each_expired_hold_exactly_once()
    {
        await using var second = fixture.CreateFactory();
        _ = second.CreateClient();
        for (var round = 0; round < 3; round++)
        {
            var items = new List<Guid>();
            var holds = new List<Guid>();
            var from = ResourceKit.Slot(31 + round, 9);
            for (var i = 0; i < 3; i++)
            {
                var item = await kit.EquipmentAsync(20);
                items.Add(item);
                for (var h = 0; h < 4; h++)
                {
                    holds.AddRange(await kit.AllocatedAsync(await kit.UndatedEventAsync(), from, from.AddHours(2), (item, 1)));
                }
            }

            foreach (var hold in holds)
            {
                await kit.ExpireAsync(hold);
            }

            // Two job instances in small batches, two direct ledger calls without the job lock, and a new hold per item
            // (which releases the item's expired holds first) all at once.
            var newEvents = new List<Guid>();
            foreach (var _ in items)
            {
                newEvents.Add(await kit.UndatedEventAsync());
            }

            var token = await kit.OrganizerAsync();
            var jobs = Task.WhenAll(RunAsync(fixture.Factory, batchSize: 2), RunAsync(second, batchSize: 2), LedgerAsync(fixture.Factory), LedgerAsync(second));
            var requests = Task.WhenAll(items.Select((item, i) => kit.AllocateAsync(newEvents[i], from, from.AddHours(2), [(item, 1)], token)));
            await jobs;

            foreach (var response in await requests)
            {
                response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            }

            foreach (var hold in holds)
            {
                (await kit.StatusAsync(hold)).Should().Be("Released", $"round {round}");
                (await AuditCountAsync(hold)).Should().Be(1, $"hold {hold} was released once");
            }
        }
    }

    private static async Task<JobRunSummary> RunAsync(WebApplicationFactory<Program> factory, int? batchSize = null)
    {
        var services = factory.Services;
        var job = services.GetRequiredService<ReleaseExpiredAllocationHoldsJob>();
        var options = services.GetRequiredService<IOptionsMonitor<JobOptions>>().Get(ReleaseExpiredAllocationHoldsJob.JobName);
        var run = new JobOptions { BatchSize = batchSize ?? options.BatchSize, MaxBatchesPerRun = 100, Interval = options.Interval };
        return await services.GetRequiredService<JobRunner>().RunOnceAsync(job, run, CancellationToken.None);
    }

    /// <summary>The ledger directly, without the job lock: the equipment lock and conditional UPDATE alone release each hold once.</summary>
    private static async Task<int> LedgerAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<AllocationLedger>();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var changes = await ledger.ReleaseExpiredAsync(null, DateTime.UtcNow, 1000, null, CancellationToken.None);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return changes.Count;
        });
    }

    private async Task<long> AuditCountAsync(Guid id) =>
        await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM audit_logs WHERE entity_id = '{id}' AND action = 'allocation.expired'");
}
