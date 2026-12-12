using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Counts database commands that fail with SQLSTATE 40P01 (deadlock detected). The API's retrying execution strategy
/// re-runs such a transaction, so a deadlock never reaches a response: this is how the tests still see it at once.
/// (EF Core's CommandError log line does not carry the exception, so the logs cannot show it.)
/// </summary>
public sealed class DeadlockRecorder : DbCommandInterceptor
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        Record(eventData);
        base.CommandFailed(command, eventData);
    }

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Record(eventData);
        return base.CommandFailedAsync(command, eventData, cancellationToken);
    }

    private void Record(CommandErrorEventData eventData)
    {
        for (var ex = eventData.Exception; ex is not null; ex = ex.InnerException)
        {
            if (ex is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected })
            {
                Interlocked.Increment(ref _count);
                return;
            }
        }
    }
}
