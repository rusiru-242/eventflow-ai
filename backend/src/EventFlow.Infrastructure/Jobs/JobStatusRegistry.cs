using System.Collections.Concurrent;

namespace EventFlow.Infrastructure.Jobs;

public enum JobOutcome
{
    Running,
    Succeeded,
    Failed,
    Skipped,
}

/// <summary>The last run of one job in this process.</summary>
public sealed record JobRunStatus(DateTime StartedAt, DateTime? FinishedAt, JobOutcome Outcome, int ItemsProcessed);

/// <summary>
/// The last run of each recurring job, kept in memory by this API instance (GET /admin/system-health). Another
/// instance has its own record, and a restart forgets it. Errors are only logged: no message is kept here.
/// </summary>
public sealed class JobStatusRegistry
{
    private readonly ConcurrentDictionary<string, JobRunStatus> _runs = new(StringComparer.Ordinal);

    public void Set(string job, JobRunStatus status) => _runs[job] = status;

    public JobRunStatus? Get(string job) => _runs.GetValueOrDefault(job);
}
