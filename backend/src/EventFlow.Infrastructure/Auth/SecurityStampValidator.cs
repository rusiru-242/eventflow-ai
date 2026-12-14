using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Auth;

/// <summary>
/// Rejects access tokens whose security-stamp fingerprint is outdated (role change, password change, lockout,
/// logout-all) or whose user is locked out. The current fingerprint is cached per user for at most
/// <see cref="JwtOptions.SecurityStampCacheSeconds"/>; changes made by this API instance evict the entry at once.
/// </summary>
public sealed class SecurityStampValidator(
    IMemoryCache cache, IServiceScopeFactory scopeFactory, IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    /// <summary>Extra time a stale entry stays in memory; freshness is decided by <see cref="Entry.FreshUntil"/>.</summary>
    private static readonly TimeSpan EvictionMargin = TimeSpan.FromMinutes(5);

    private sealed record Entry(string? StampHash, DateTimeOffset FreshUntil);

    public async Task<bool> IsCurrentAsync(Guid userId, string? stampHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(stampHash))
        {
            return false;
        }

        var key = CacheKey(userId);
        if (!cache.TryGetValue(key, out Entry? entry) || entry is null || timeProvider.GetUtcNow() >= entry.FreshUntil)
        {
            entry = await LoadAsync(userId, cancellationToken);
            var window = TimeSpan.FromSeconds(options.Value.SecurityStampCacheSeconds);
            if (window > TimeSpan.Zero)
            {
                cache.Set(key, entry, window + EvictionMargin);
            }
        }

        return entry.StampHash is not null && string.Equals(entry.StampHash, stampHash, StringComparison.Ordinal);
    }

    public void Invalidate(Guid userId) => cache.Remove(CacheKey(userId));

    private async Task<Entry> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var freshUntil = now.AddSeconds(options.Value.SecurityStampCacheSeconds);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.SecurityStamp, u.LockoutEnd })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null || (user.LockoutEnd is { } end && end > now))
        {
            return new Entry(null, freshUntil);
        }

        return new Entry(TokenHashing.SecurityStampHash(user.SecurityStamp), freshUntil);
    }

    private static string CacheKey(Guid userId) => "auth:sst:" + userId.ToString("N");
}
