using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Logs once at start-up which recurring jobs are enabled (names only), so it is obvious whether this instance will
/// touch the database in the background. Development disables every job by default (appsettings.Development.json).
/// </summary>
public sealed partial class JobSummaryService(IOptionsMonitor<JobOptions> options, ILogger<JobSummaryService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var enabled = JobsDependencyInjection.JobNames.Where(name => options.Get(name).Enabled).ToList();
        LogEnabled(logger, enabled.Count == 0 ? "none" : string.Join(", ", enabled));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Recurring jobs enabled: {Jobs}")]
    private static partial void LogEnabled(ILogger logger, string jobs);
}
