using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Platform;

public enum IdempotencyState
{
    /// <summary>The key is new and now reserved for this request.</summary>
    Started,

    /// <summary>The same request already completed: replay its response.</summary>
    Replay,

    /// <summary>The key was used for a different request body.</summary>
    Mismatch,

    /// <summary>The first request with this key is still running.</summary>
    InFlight,
}

public sealed record IdempotencyBegin(IdempotencyState State, int? Status = null, string? Body = null);

/// <summary>
/// Backs the <c>Idempotency-Key</c> header with the <c>idempotency_keys</c> table (one row per key and user).
/// Each call is its own statement outside the business transaction, so the reservation is visible to a parallel
/// retry while the first request is still running.
/// </summary>
public sealed class IdempotencyStore(EventFlowDbContext db, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async Task<IdempotencyBegin> BeginAsync(string key, Guid userId, string endpoint, byte[] requestHash, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var expires = now + Lifetime;
            var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO idempotency_keys (key, user_id, endpoint, request_hash, expires_at, created_at, updated_at)
                 VALUES ({key}, {userId}, {endpoint}, {requestHash}, {expires}, {now}, {now})
                 ON CONFLICT (key, user_id) DO NOTHING
                 """, ct);
            if (inserted == 1)
            {
                return new IdempotencyBegin(IdempotencyState.Started);
            }

            var existing = await db.IdempotencyKeys.AsNoTracking()
                .FirstOrDefaultAsync(k => k.Key == key && k.UserId == userId, ct);
            if (existing is null)
            {
                continue; // abandoned in between: try again
            }

            if (existing.ExpiresAt <= now)
            {
                await db.Database.ExecuteSqlAsync(
                    $"DELETE FROM idempotency_keys WHERE key = {key} AND user_id = {userId} AND expires_at <= {now}", ct);
                continue;
            }

            if (!existing.RequestHash.AsSpan().SequenceEqual(requestHash) || existing.Endpoint != endpoint)
            {
                return new IdempotencyBegin(IdempotencyState.Mismatch);
            }

            return existing.ResponseStatus is { } status
                ? new IdempotencyBegin(IdempotencyState.Replay, status, existing.ResponseBody)
                : new IdempotencyBegin(IdempotencyState.InFlight);
        }

        return new IdempotencyBegin(IdempotencyState.InFlight);
    }

    /// <summary>Stores the response so retries get the same answer. <paramref name="jsonBody"/> must be JSON or null.</summary>
    public async Task CompleteAsync(string key, Guid userId, int status, string? jsonBody, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlAsync(
            $"""
             UPDATE idempotency_keys SET response_status = {status}, response_body = CAST({jsonBody} AS jsonb), updated_at = {now}
              WHERE key = {key} AND user_id = {userId}
             """, ct);
    }

    /// <summary>Releases the key after a failure that should not be replayed (an exception or a 5xx).</summary>
    public async Task AbandonAsync(string key, Guid userId, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"DELETE FROM idempotency_keys WHERE key = {key} AND user_id = {userId} AND response_status IS NULL", ct);
}
