using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure.Jobs;

/// <summary>
/// Runs a job batch in one transaction that first takes <c>pg_try_advisory_xact_lock(&lt;job key&gt;)</c>. If another
/// instance holds it, the batch is skipped. The lock is released when the transaction ends, so a crashed instance
/// never leaves it behind, and it works through the Neon pooler (no session state survives the transaction).
/// Row-level work additionally uses conditional updates, so even overlapping batches change each row once.
/// </summary>
public sealed class PostgresJobLock : IJobLock
{
    public Task<JobLockOutcome> RunExclusiveAsync(
        string jobName, IServiceProvider services, Func<CancellationToken, Task<JobBatchResult>> batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(batch);
        var db = services.GetRequiredService<EventFlowDbContext>();
        var key = JobLockKeys.For(jobName);
        return db.InTransactionAsync(async ct =>
        {
            var acquired = await RawSql.ScalarAsync<bool>(db, "SELECT pg_try_advisory_xact_lock(@p0)", [key], ct);
            return acquired ? new JobLockOutcome(true, await batch(ct)) : new JobLockOutcome(false, default);
        }, cancellationToken);
    }
}
