using EventFlow.Infrastructure.Jobs;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EventFlow.UnitTests.Venues;

/// <summary>The job runner and hosted service with a fake lock (no database).</summary>
public class JobFrameworkTests
{
    private sealed class FakeLock(bool acquire) : IJobLock
    {
        public int Calls { get; private set; }

        public async Task<JobLockOutcome> RunExclusiveAsync(
            string jobName, IServiceProvider services, Func<CancellationToken, Task<JobBatchResult>> batch, CancellationToken cancellationToken)
        {
            Calls++;
            return acquire ? new JobLockOutcome(true, await batch(cancellationToken)) : new JobLockOutcome(false, default);
        }
    }

    private sealed class ScriptedJob(params Func<JobBatchResult>[] batches) : IRecurringJob
    {
        private int _next;

        public int Runs => _next;

        public string Name => "Scripted";

        public Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken)
        {
            var step = batches[Math.Min(_next, batches.Length - 1)];
            _next++;
            return Task.FromResult(step());
        }
    }

    private static JobRunner Runner(IJobLock jobLock) =>
        new(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), jobLock, NullLogger<JobRunner>.Instance);

    [Fact]
    public async Task A_run_continues_while_batches_are_full_and_sums_the_counts()
    {
        var job = new ScriptedJob(() => new(10, true), () => new(10, true), () => new(3, false));
        var summary = await Runner(new FakeLock(true)).RunOnceAsync(job, new JobOptions(), CancellationToken.None);
        summary.Should().Be(summary with { Skipped = false, Batches = 3, Processed = 23 });
        job.Runs.Should().Be(3);
    }

    [Fact]
    public async Task A_run_stops_at_the_batch_limit()
    {
        var job = new ScriptedJob(() => new(5, true));
        var summary = await Runner(new FakeLock(true)).RunOnceAsync(job, new JobOptions { MaxBatchesPerRun = 4 }, CancellationToken.None);
        summary.Batches.Should().Be(4);
        summary.Processed.Should().Be(20);
    }

    [Fact]
    public async Task A_run_is_skipped_without_the_lock_and_the_job_does_not_run()
    {
        var job = new ScriptedJob(() => new(1, false));
        var jobLock = new FakeLock(false);
        var summary = await Runner(jobLock).RunOnceAsync(job, new JobOptions(), CancellationToken.None);
        summary.Skipped.Should().BeTrue();
        summary.Processed.Should().Be(0);
        job.Runs.Should().Be(0);
        jobLock.Calls.Should().Be(1);
    }

    [Fact]
    public async Task The_hosted_service_survives_a_failing_run_and_keeps_its_interval()
    {
        var calls = 0;
        var job = new ScriptedJob(
            () => { Interlocked.Increment(ref calls); throw new InvalidOperationException("boom"); },
            () => { Interlocked.Increment(ref calls); return new(1, false); });
        var options = new JobOptions { Interval = TimeSpan.FromSeconds(1), InitialDelay = TimeSpan.Zero };
        using var service = new RecurringJobService<ScriptedJob>(job, Runner(new FakeLock(true)), new StaticOptions(options),
            TimeProvider.System, NullLogger<RecurringJobService<ScriptedJob>>.Instance);

        await service.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref calls) < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        await service.StopAsync(CancellationToken.None);
        calls.Should().BeGreaterThanOrEqualTo(2, "the failed run is logged and the next one still happens");
        service.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue("shutdown is graceful");
    }

    [Fact]
    public async Task A_disabled_job_never_runs()
    {
        var job = new ScriptedJob(() => new(1, false));
        using var service = new RecurringJobService<ScriptedJob>(job, Runner(new FakeLock(true)),
            new StaticOptions(new JobOptions { Enabled = false, InitialDelay = TimeSpan.Zero }), TimeProvider.System,
            NullLogger<RecurringJobService<ScriptedJob>>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;
        await service.StopAsync(CancellationToken.None);
        job.Runs.Should().Be(0);
    }

    [Fact]
    public void Lock_keys_are_stable_and_distinct_per_job()
    {
        JobLockKeys.For(ReleaseExpiredVenueHoldsJob.JobName).Should().Be(JobLockKeys.For("ReleaseExpiredVenueHolds"));
        JobLockKeys.For(ReleaseExpiredVenueHoldsJob.JobName).Should().NotBe(JobLockKeys.For(CleanupIdempotencyKeysJob.JobName));
        JobsDependencyInjection.JobNames.Should().OnlyHaveUniqueItems()
            .And.Contain([ReleaseExpiredVenueHoldsJob.JobName, CleanupIdempotencyKeysJob.JobName]);
    }

    [Fact]
    public void Job_options_are_validated()
    {
        JobOptions.Validate(new JobOptions()).Should().BeNull();
        JobOptions.Validate(new JobOptions { Interval = TimeSpan.FromMilliseconds(10) }).Should().NotBeNull();
        JobOptions.Validate(new JobOptions { BatchSize = 0 }).Should().NotBeNull();
        JobOptions.Validate(new JobOptions { MaxBatchesPerRun = 0 }).Should().NotBeNull();
        JobOptions.Validate(new JobOptions { InitialDelay = TimeSpan.FromSeconds(-1) }).Should().NotBeNull();
    }

    private sealed class StaticOptions(JobOptions options) : IOptionsMonitor<JobOptions>
    {
        public JobOptions CurrentValue => options;

        public JobOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<JobOptions, string?> listener) => null;
    }
}
