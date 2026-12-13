using System.Data.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EventFlow.Infrastructure.Common;

/// <summary>
/// The in-process "kick" of the outbox dispatcher: <see cref="Kick"/> wakes it at once instead of waiting for its
/// fallback poll. Several kicks while it is busy collapse into one wake-up. It only reaches the dispatcher of this API
/// instance; messages written by another instance are picked up by that instance's kick or by the poll.
/// </summary>
public sealed class OutboxSignal : IJobTrigger, IDisposable
{
    private readonly SemaphoreSlim signal = new(0, 1);
    private long kicks;

    /// <summary>How many kicks were sent (diagnostics and tests).</summary>
    public long Kicks => Interlocked.Read(ref kicks);

    public void Kick()
    {
        Interlocked.Increment(ref kicks);
        lock (signal)
        {
            if (signal.CurrentCount == 0)
            {
                signal.Release();
            }
        }
    }

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        await signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => signal.Dispose();
}

/// <summary>
/// Kicks the dispatcher after outbox rows are committed: on <c>SaveChanges</c> outside a transaction, or when the
/// explicit transaction that saved them commits. A rolled-back transaction sends no kick. Scoped (one per DbContext).
/// </summary>
public sealed class OutboxKickInterceptor(OutboxSignal signal) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private bool pending;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        KickIfCommitted(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        KickIfCommitted(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Flush();

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Flush();
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => pending = false;

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        pending = false;
        return Task.CompletedTask;
    }

    private void Track(DbContext? context)
    {
        if (context is not null &&
            context.ChangeTracker.Entries<OutboxMessage>().Any(e => e.State == EntityState.Added))
        {
            pending = true;
        }
    }

    private void KickIfCommitted(DbContext? context)
    {
        if (context?.Database.CurrentTransaction is null)
        {
            Flush();
        }
    }

    private void Flush()
    {
        if (pending)
        {
            pending = false;
            signal.Kick();
        }
    }
}
