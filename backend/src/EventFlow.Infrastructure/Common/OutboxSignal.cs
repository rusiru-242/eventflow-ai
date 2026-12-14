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
public class OutboxSignal : IJobTrigger, IDisposable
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

    public void Dispose()
    {
        signal.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>Outbox types that are work for another dispatcher, not notifications.</summary>
public static class AiMessageTypes
{
    /// <summary>Send one AI run to the AI service (delivered by the AI run dispatcher).</summary>
    public const string RunRequested = "ai.run_requested";
}

/// <summary>The kick of the AI run dispatcher: the same mechanism, woken only by <c>ai.run_requested</c> messages.</summary>
public sealed class AiDispatchSignal : OutboxSignal;

/// <summary>
/// Kicks the dispatcher after outbox rows are committed: on <c>SaveChanges</c> outside a transaction, or when the
/// explicit transaction that saved them commits. A rolled-back transaction sends no kick. Scoped (one per DbContext).
/// </summary>
public sealed class OutboxKickInterceptor(OutboxSignal signal, AiDispatchSignal aiSignal) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private bool pending;
    private bool aiPending;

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

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => pending = aiPending = false;

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        pending = aiPending = false;
        return Task.CompletedTask;
    }

    private void Track(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<OutboxMessage>().Where(e => e.State == EntityState.Added))
        {
            if (entry.Entity.Type == AiMessageTypes.RunRequested)
            {
                aiPending = true;
            }
            else
            {
                pending = true;
            }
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

        if (aiPending)
        {
            aiPending = false;
            aiSignal.Kick();
        }
    }
}
