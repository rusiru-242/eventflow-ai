using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Settings of one recurring job, bound from <c>Jobs:&lt;Name&gt;</c> (for example <c>Jobs__ReleaseExpiredVenueHolds__Enabled=false</c>).
/// The integration-test host turns every job off unless a test enables it.
/// </summary>
public sealed class JobOptions
{
    public const string SectionName = "Jobs";

    public bool Enabled { get; set; } = true;

    /// <summary>Time between runs. A run that found a full batch continues at once (up to <see cref="MaxBatchesPerRun"/>).</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Delay before the first run after start-up, so start-up is not slowed down.</summary>
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(15);

    public int BatchSize { get; set; } = 500;

    public int MaxBatchesPerRun { get; set; } = 20;

    public static string? Validate(JobOptions o) =>
        o.Interval < TimeSpan.FromSeconds(1) ? "Interval must be at least 1 second."
        : o.InitialDelay < TimeSpan.Zero ? "InitialDelay must not be negative."
        : o.BatchSize is < 1 or > 10_000 ? "BatchSize must be between 1 and 10000."
        : o.MaxBatchesPerRun is < 1 or > 1_000 ? "MaxBatchesPerRun must be between 1 and 1000."
        : null;
}

/// <summary>What one batch did: how many rows it changed and whether a full batch suggests more work is waiting.</summary>
public readonly record struct JobBatchResult(int Processed, bool HasMore);

/// <summary>
/// A recurring job. <see cref="RunBatchAsync"/> runs inside the job's cluster-wide lock and one database transaction
/// (see <see cref="IJobLock"/>), using services from <paramref name="services"/> (one scope per batch).
/// </summary>
public interface IRecurringJob
{
    /// <summary>Stable name: the configuration section and the advisory-lock key are derived from it.</summary>
    string Name { get; }

    Task<JobBatchResult> RunBatchAsync(IServiceProvider services, int batchSize, CancellationToken cancellationToken);
}

/// <summary>
/// A job that runs without the cluster-wide lock: every API instance may run it at the same time. It manages its own
/// transactions and must make concurrent batches safe itself (the outbox dispatcher claims rows with
/// <c>FOR UPDATE SKIP LOCKED</c>, so instances share the work instead of waiting for each other).
/// </summary>
public interface IConcurrentJob : IRecurringJob;

/// <summary>Wakes a job before its interval ends (an in-process signal; it does not reach other instances).</summary>
public interface IJobTrigger
{
    /// <summary>Waits until the trigger fires or <paramref name="timeout"/> passes.</summary>
    Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>A job that also runs when its <see cref="Trigger"/> fires; the interval becomes a fallback poll.</summary>
public interface ITriggeredJob : IRecurringJob
{
    IJobTrigger Trigger { get; }
}

/// <summary>The result of trying to run a batch under the job lock.</summary>
public readonly record struct JobLockOutcome(bool Acquired, JobBatchResult Result);

/// <summary>
/// Runs a batch so that only one API instance does it at a time. The PostgreSQL implementation takes a
/// transaction-scoped advisory lock, which also works through the Neon pooler (PgBouncer, transaction mode).
/// </summary>
public interface IJobLock
{
    Task<JobLockOutcome> RunExclusiveAsync(
        string jobName, IServiceProvider services, Func<CancellationToken, Task<JobBatchResult>> batch, CancellationToken cancellationToken);
}

/// <summary>Advisory-lock keys: a stable 64-bit number per job name (SHA-256 prefix), never a .NET string hash.</summary>
public static class JobLockKeys
{
    public static long For(string jobName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobName);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("eventflow:job:" + jobName));
        return BitConverter.ToInt64(hash, 0);
    }
}

/// <summary>Per-run figures, written to the log after each run.</summary>
public readonly record struct JobRunSummary(bool Skipped, int Batches, int Processed, long ElapsedMilliseconds);

/// <summary>
/// One run of a job: batches under the lock until a batch is not full or <see cref="JobOptions.MaxBatchesPerRun"/> is
/// reached. Separate from the hosted service so it can be tested with a fake lock and called directly by tests.
/// </summary>
public sealed partial class JobRunner(
    IServiceScopeFactory scopes, IJobLock jobLock, ILogger<JobRunner> logger, JobStatusRegistry? status = null)
{
    public async Task<JobRunSummary> RunOnceAsync(IRecurringJob job, JobOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var startedAt = DateTime.UtcNow;
        status?.Set(job.Name, new JobRunStatus(startedAt, null, JobOutcome.Running, 0));
        var outcome = JobOutcome.Failed;
        var items = 0;
        try
        {
            var summary = await RunBatchesAsync(job, options, cancellationToken);
            outcome = summary.Skipped ? JobOutcome.Skipped : JobOutcome.Succeeded;
            items = summary.Processed;
            return summary;
        }
        finally
        {
            status?.Set(job.Name, new JobRunStatus(startedAt, DateTime.UtcNow, outcome, items));
        }
    }

    private async Task<JobRunSummary> RunBatchesAsync(IRecurringJob job, JobOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(options);
        var stopwatch = Stopwatch.StartNew();
        var batches = 0;
        var processed = 0;
        var skipped = false;

        while (batches < options.MaxBatchesPerRun)
        {
            await using var scope = scopes.CreateAsyncScope();
            var outcome = job is IConcurrentJob
                ? new JobLockOutcome(true, await job.RunBatchAsync(scope.ServiceProvider, options.BatchSize, cancellationToken))
                : await jobLock.RunExclusiveAsync(job.Name, scope.ServiceProvider,
                    ct => job.RunBatchAsync(scope.ServiceProvider, options.BatchSize, ct), cancellationToken);
            if (!outcome.Acquired)
            {
                skipped = batches == 0;
                break;
            }

            batches++;
            processed += outcome.Result.Processed;
            if (!outcome.Result.HasMore)
            {
                break;
            }
        }

        var summary = new JobRunSummary(skipped, batches, processed, stopwatch.ElapsedMilliseconds);
        if (skipped)
        {
            LogSkipped(logger, job.Name);
        }
        else
        {
            LogCompleted(logger, job.Name, summary.Processed, summary.Batches, summary.ElapsedMilliseconds);
        }

        return summary;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Job {Job} skipped: another instance holds its lock")]
    private static partial void LogSkipped(ILogger logger, string job);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Job {Job} processed {Processed} rows in {Batches} batches ({ElapsedMs} ms)")]
    private static partial void LogCompleted(ILogger logger, string job, int processed, int batches, long elapsedMs);
}

/// <summary>
/// Hosts one <see cref="IRecurringJob"/>: waits <see cref="JobOptions.InitialDelay"/>, then runs every
/// <see cref="JobOptions.Interval"/>. A failed run is logged and the next one is attempted; an exception never stops
/// the host. Stops promptly on shutdown (the in-flight transaction is rolled back by cancellation).
/// </summary>
public sealed partial class RecurringJobService<TJob>(
    TJob job, JobRunner runner, IOptionsMonitor<JobOptions> options, TimeProvider timeProvider,
    ILogger<RecurringJobService<TJob>> logger) : BackgroundService
    where TJob : class, IRecurringJob
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Get(job.Name);
        if (!settings.Enabled)
        {
            LogDisabled(logger, job.Name);
            return;
        }

        LogStarted(logger, job.Name, settings.Interval);
        try
        {
            await Task.Delay(settings.InitialDelay, timeProvider, stoppingToken);
            if (job is ITriggeredJob triggered)
            {
                // Run, then wait for the trigger or the interval (a fallback poll), whichever comes first.
                while (!stoppingToken.IsCancellationRequested)
                {
                    if (!await RunSafelyAsync(stoppingToken))
                    {
                        break;
                    }

                    await triggered.Trigger.WaitAsync(options.Get(job.Name).Interval, stoppingToken);
                }
            }
            else
            {
                using var timer = new PeriodicTimer(settings.Interval, timeProvider);
                do
                {
                    if (!await RunSafelyAsync(stoppingToken))
                    {
                        break;
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }

        LogStopped(logger, job.Name);
    }

    /// <summary>One run; false when shutting down. A failure is logged and the next run is attempted.</summary>
    private async Task<bool> RunSafelyAsync(CancellationToken stoppingToken)
    {
        try
        {
            await runner.RunOnceAsync(job, options.Get(job.Name), stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
#pragma warning disable CA1031 // A job failure must never take the API down; it is logged and retried next interval.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex, job.Name);
            return true;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Job} is disabled by configuration")]
    private static partial void LogDisabled(ILogger logger, string job);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Job} started; interval {Interval}")]
    private static partial void LogStarted(ILogger logger, string job, TimeSpan interval);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} run failed; it will run again at the next interval")]
    private static partial void LogFailed(ILogger logger, Exception exception, string job);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Job} stopped")]
    private static partial void LogStopped(ILogger logger, string job);
}
