using System.Net;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Venues;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>§7 tests 7 and 8: the hold-expiry job (also with two instances at once) and the idempotency-key cleanup.</summary>
public class JobTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly VenueKit kit = new(fixture);

    [Fact]
    public async Task The_expiry_job_releases_expired_holds_once_and_frees_the_slot()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, expired, from, to) = await kit.HeldAsync(venue);
        var (_, live, _, _) = await kit.HeldAsync(venue, startsIn: TimeSpan.FromDays(40));
        await kit.ExpireHoldAsync(expired);

        var summary = await RunAsync(fixture.Factory, ReleaseExpiredVenueHoldsJob.JobName);
        summary.Skipped.Should().BeFalse();
        summary.Processed.Should().BeGreaterThanOrEqualTo(1);

        (await StatusAsync(expired)).Should().Be(BookingStatus.Released);
        (await StatusAsync(live)).Should().Be(BookingStatus.Held, "unexpired holds are left alone");
        (await AuditCountAsync(expired)).Should().Be(1);
        (await fixture.Database.WithDbAsync(db => db.OutboxMessages.Where(o => o.Type == "reservation.expired").Select(o => o.Payload).ToListAsync()))
            .Should().Contain(p => p.Contains(expired.ToString()));
        var changes = await fixture.Database.WithDbAsync(db => db.AuditLogs
            .Where(a => a.Action == "reservation.expired" && a.EntityId == expired.ToString()).Select(a => a.Changes).SingleAsync());
        var details = System.Text.Json.Nodes.JsonNode.Parse(changes)!;
        details["from"]!.GetValue<string>().Should().Be("Held");
        details["to"]!.GetValue<string>().Should().Be("Released");

        // The slot is free: search finds the venue and a new hold succeeds.
        var search = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/venues/search?from={EventKit.Iso(from)}&to={EventKit.Iso(to)}&pageSize=100", await kit.TokenAsync(EventKit.Organizer)));
        search["items"]!.AsArray().Select(i => i!["venue"]!["id"]!.GetValue<Guid>()).Should().Contain(venue);
        var next = await kit.DraftEventAsync(withDates: false);
        (await kit.HoldAsync(next.Id, venue, from, to)).StatusCode.Should().Be(HttpStatusCode.Created);

        // A second run finds nothing more to do for that hold.
        await RunAsync(fixture.Factory, ReleaseExpiredVenueHoldsJob.JobName);
        (await AuditCountAsync(expired)).Should().Be(1);
    }

    [Fact]
    public async Task Two_api_instances_running_the_job_at_once_release_each_hold_exactly_once()
    {
        await using var second = fixture.CreateFactory();
        _ = second.CreateClient();
        for (var round = 0; round < 3; round++)
        {
            var holds = new List<Guid>();
            for (var v = 0; v < 3; v++)
            {
                var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
                for (var i = 0; i < 4; i++)
                {
                    var ev = await kit.DraftEventAsync(withDates: false);
                    var from = VenueKit.Slot(60 + i, round * 3);
                    var hold = await kit.HoldAsync(ev.Id, venue, from, from.AddHours(2));
                    hold.StatusCode.Should().Be(HttpStatusCode.Created, await hold.Content.ReadAsStringAsync());
                    holds.Add((await EventKit.JsonAsync(hold))["id"]!.GetValue<Guid>());
                }
            }

            foreach (var hold in holds)
            {
                await kit.ExpireHoldAsync(hold);
            }

            // Small batches so the two instances interleave; plus two direct ledger calls that bypass the job lock.
            var results = await Task.WhenAll(
                RunAsync(fixture.Factory, ReleaseExpiredVenueHoldsJob.JobName, batchSize: 2),
                RunAsync(second, ReleaseExpiredVenueHoldsJob.JobName, batchSize: 2),
                LedgerAsync(fixture.Factory),
                LedgerAsync(second));

            results.Sum(r => r.Processed).Should().Be(holds.Count, $"round {round}: each hold is released by exactly one caller");
            foreach (var hold in holds)
            {
                (await StatusAsync(hold)).Should().Be(BookingStatus.Released);
                (await AuditCountAsync(hold)).Should().Be(1, $"hold {hold} was released once");
            }
        }
    }

    [Fact]
    public async Task A_run_is_skipped_while_another_instance_holds_the_job_lock()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, expired, _, _) = await kit.HeldAsync(venue);
        await kit.ExpireHoldAsync(expired);

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({JobLockKeys.For(ReleaseExpiredVenueHoldsJob.JobName)})");

            var skipped = await RunAsync(fixture.Factory, ReleaseExpiredVenueHoldsJob.JobName);
            skipped.Skipped.Should().BeTrue();
            (await StatusAsync(expired)).Should().Be(BookingStatus.Held);
            await transaction.RollbackAsync();
        }

        (await RunAsync(fixture.Factory, ReleaseExpiredVenueHoldsJob.JobName)).Skipped.Should().BeFalse();
        (await StatusAsync(expired)).Should().Be(BookingStatus.Released);
    }

    [Fact]
    public async Task The_hosted_job_runs_on_its_interval_when_enabled_and_logs_its_counts()
    {
        await using var enabled = fixture.CreateFactory(s =>
        {
            s[$"Jobs:{ReleaseExpiredVenueHoldsJob.JobName}:Enabled"] = "true";
            s[$"Jobs:{ReleaseExpiredVenueHoldsJob.JobName}:Interval"] = "00:00:01";
            s[$"Jobs:{ReleaseExpiredVenueHoldsJob.JobName}:InitialDelay"] = "00:00:00";
        });
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, expired, _, _) = await kit.HeldAsync(venue);
        await kit.ExpireHoldAsync(expired);
        _ = enabled.CreateClient(); // starts the host and its hosted services

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (await StatusAsync(expired) != BookingStatus.Released && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200);
        }

        (await StatusAsync(expired)).Should().Be(BookingStatus.Released);
        fixture.Logs.Lines.Should().Contain(l => l.Contains("Job \"ReleaseExpiredVenueHolds\" processed", StringComparison.Ordinal)
                                                 || l.Contains("Job ReleaseExpiredVenueHolds processed", StringComparison.Ordinal));
        fixture.Logs.Lines.Should().Contain(l => l.Contains("CleanupIdempotencyKeys", StringComparison.Ordinal) && l.Contains("disabled", StringComparison.Ordinal));
        fixture.Logs.Lines.Should().Contain(l => l.Contains("Recurring jobs enabled", StringComparison.Ordinal)
                                                 && l.Contains(ReleaseExpiredVenueHoldsJob.JobName, StringComparison.Ordinal)
                                                 && !l.Contains("CleanupIdempotencyKeys", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_idempotency_cleanup_deletes_only_expired_keys()
    {
        var userId = await fixture.Database.WithDbAsync(db => db.Users.Where(u => u.Email == EventKit.Attendee).Select(u => u.Id).SingleAsync());
        var expiredKeys = Enumerable.Range(0, 5).Select(i => $"expired-{Guid.NewGuid():N}").ToList();
        var liveKeys = Enumerable.Range(0, 3).Select(i => $"live-{Guid.NewGuid():N}").ToList();
        await fixture.Database.WithDbAsync(async db =>
        {
            foreach (var (key, expires) in expiredKeys.Select(k => (k, DateTime.UtcNow.AddHours(-1)))
                         .Concat(liveKeys.Select(k => (k, DateTime.UtcNow.AddHours(5)))))
            {
                await db.Database.ExecuteSqlAsync(
                    $"""
                     INSERT INTO idempotency_keys (key, user_id, endpoint, request_hash, expires_at, created_at, updated_at)
                     VALUES ({key}, {userId}, 'POST /test', {new byte[32]}, {expires}, now(), now())
                     """);
            }
        });

        var summary = await RunAsync(fixture.Factory, CleanupIdempotencyKeysJob.JobName, batchSize: 2);
        summary.Processed.Should().BeGreaterThanOrEqualTo(expiredKeys.Count);
        summary.Batches.Should().BeGreaterThan(1, "a full batch continues with the next one");

        var left = await fixture.Database.WithDbAsync(db => db.IdempotencyKeys.Where(k => k.UserId == userId).Select(k => k.Key).ToListAsync());
        left.Should().Contain(liveKeys).And.NotContain(expiredKeys);
    }

    private static async Task<JobRunSummary> RunAsync(WebApplicationFactory<Program> factory, string jobName, int? batchSize = null)
    {
        var services = factory.Services;
        IRecurringJob job = jobName == ReleaseExpiredVenueHoldsJob.JobName
            ? services.GetRequiredService<ReleaseExpiredVenueHoldsJob>()
            : services.GetRequiredService<CleanupIdempotencyKeysJob>();
        var options = services.GetRequiredService<IOptionsMonitor<JobOptions>>().Get(jobName);
        var run = new JobOptions { BatchSize = batchSize ?? options.BatchSize, MaxBatchesPerRun = 100, Interval = options.Interval };
        return await services.GetRequiredService<JobRunner>().RunOnceAsync(job, run, CancellationToken.None);
    }

    /// <summary>The ledger directly, without the job lock: the conditional UPDATE alone must still release each hold once.</summary>
    private static async Task<JobRunSummary> LedgerAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ReservationLedger>();
        var strategy = db.Database.CreateExecutionStrategy();
        var released = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var changes = await ledger.ReleaseExpiredAsync(null, DateTime.UtcNow, 1000, null, CancellationToken.None);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return changes.Count;
        });
        return new JobRunSummary(false, 1, released, 0);
    }

    private Task<BookingStatus> StatusAsync(Guid id) =>
        fixture.Database.WithDbAsync(db => db.VenueReservations.AsNoTracking().Where(r => r.Id == id).Select(r => r.Status).SingleAsync());

    private Task<int> AuditCountAsync(Guid id) =>
        fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "reservation.expired" && a.EntityId == id.ToString()));
}
