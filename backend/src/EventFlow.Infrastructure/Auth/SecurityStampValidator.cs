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
    private sealed record Entry(string? StampHash);

    public async Task<bool> IsCurrentAsync(Guid userId, string? stampHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(stampHash))
        {
            return false;
        }

        var key = CacheKey(userId);
        if (!cache.TryGetValue(key, out Entry? entry) || entry is null)
        {
            entry = await LoadAsync(userId, cancellationToken);
            var seconds = options.Value.SecurityStampCacheSeconds;
            if (seconds > 0)
            {
                cache.Set(key, entry, TimeSpan.FromSeconds(seconds));
            }
        }

        return entry.StampHash is not null && string.Equals(entry.StampHash, stampHash, StringComparison.Ordinal);
    }

    public void Invalidate(Guid userId) => cache.Remove(CacheKey(userId));

    private async Task<Entry> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.SecurityStamp, u.LockoutEnd })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null || (user.LockoutEnd is { } end && end > timeProvider.GetUtcNow()))
        {
            return new Entry(null);
        }

        return new Entry(TokenHashing.SecurityStampHash(user.SecurityStamp));
    }

    private static string CacheKey(Guid userId) => "auth:sst:" + userId.ToString("N");
}
