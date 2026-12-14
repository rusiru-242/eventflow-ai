using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace EventFlow.Infrastructure.Jobs;

public static class JobsDependencyInjection
{
    /// <summary>Every recurring job by name (the integration-test host disables all of them by default).</summary>
    public static IReadOnlyList<string> JobNames { get; } =
        [
            ReleaseExpiredVenueHoldsJob.JobName, ReleaseExpiredAllocationHoldsJob.JobName, CleanupIdempotencyKeysJob.JobName,
            ApprovalReminderJob.JobName, OutboxDispatcherJob.JobName, CleanupProcessedOutboxJob.JobName, AiRunDispatcherJob.JobName,
        ];

    /// <summary>The recurring jobs of the API. Each can be turned off with <c>Jobs:&lt;Name&gt;:Enabled=false</c>.</summary>
    public static IServiceCollection AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRecurringJob<ReleaseExpiredVenueHoldsJob>(configuration, ReleaseExpiredVenueHoldsJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromMinutes(1);
            o.BatchSize = 500;
        });
        services.AddRecurringJob<ReleaseExpiredAllocationHoldsJob>(configuration, ReleaseExpiredAllocationHoldsJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromMinutes(1);
            o.BatchSize = 500;
        });
        services.AddRecurringJob<CleanupIdempotencyKeysJob>(configuration, CleanupIdempotencyKeysJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromHours(1);
            o.BatchSize = 1000;
        });
        services.AddRecurringJob<ApprovalReminderJob>(configuration, ApprovalReminderJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromMinutes(15);
            o.BatchSize = 200;
        });
        // Kick-driven (OutboxSignal): the interval is only the fallback poll for retries and other instances' messages.
        services.AddRecurringJob<OutboxDispatcherJob>(configuration, OutboxDispatcherJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromSeconds(30);
            o.InitialDelay = TimeSpan.FromSeconds(5);
            o.BatchSize = 100;
        });
        // Kick-driven (AiDispatchSignal); the interval only picks up other instances' runs and stalled ones.
        services.AddRecurringJob<AiRunDispatcherJob>(configuration, AiRunDispatcherJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromSeconds(30);
            o.InitialDelay = TimeSpan.FromSeconds(5);
            o.BatchSize = 10;
        });
        services.AddRecurringJob<CleanupProcessedOutboxJob>(configuration, CleanupProcessedOutboxJob.JobName, o =>
        {
            o.Interval = TimeSpan.FromHours(1);
            o.BatchSize = 1000;
        });
        services.AddSingleton<IHostedService, JobSummaryService>();
        return services;
    }

    /// <summary>The job framework: the runner and the PostgreSQL advisory lock.</summary>
    public static IServiceCollection AddJobFramework(this IServiceCollection services)
    {
        services.TryAddSingleton<IJobLock, PostgresJobLock>();
        services.TryAddSingleton<JobStatusRegistry>();
        services.TryAddSingleton<JobRunner>();
        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TJob"/> as a hosted recurring job with options from <c>Jobs:&lt;name&gt;</c>.
    /// <paramref name="defaults"/> sets the job's own defaults before configuration is applied.
    /// </summary>
    public static IServiceCollection AddRecurringJob<TJob>(
        this IServiceCollection services, IConfiguration configuration, string name, Action<JobOptions>? defaults = null)
        where TJob : class, IRecurringJob
    {
        services.AddJobFramework();
        var builder = services.AddOptions<JobOptions>(name);
        if (defaults is not null)
        {
            builder.Configure(defaults);
        }

        builder.Bind(configuration.GetSection($"{JobOptions.SectionName}:{name}"))
            .Validate(o => JobOptions.Validate(o) is null, $"{JobOptions.SectionName}:{name} is invalid (interval ≥ 1 s, batch size 1–10000).")
            .ValidateOnStart();
        services.AddSingleton<TJob>();
        services.AddSingleton<IHostedService, RecurringJobService<TJob>>();
        return services;
    }
}
