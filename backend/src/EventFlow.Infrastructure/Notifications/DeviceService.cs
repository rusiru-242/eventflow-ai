using System.Security.Cryptography;
using System.Text;
using EventFlow.Application.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Notifications;

/// <summary>A registered device as its owner sees it. The provider token is never returned.</summary>
public sealed record DeviceResponse(Guid Id, DevicePlatform Platform, DateTime CreatedAt, DateTime LastSeenAt, bool CurrentSession);

/// <summary>The signed-in user's push registrations.</summary>
public sealed class DeviceService(EventFlowDbContext db, AuditWriter audit, TimeProvider timeProvider)
{
    /// <summary>A user keeps at most this many active devices; the longest unseen one is revoked to make room.</summary>
    public const int MaxActivePerUser = 10;

    public const string RegisteredAction = "device.registered";
    public const string RevokedAction = "device.revoked";
    private const string EntityName = "DeviceToken";

    /// <summary>
    /// Registers the token or refreshes it (idempotent). A token belongs to one account at a time: registrations of it by
    /// other users (someone else signed in on this phone) are revoked.
    /// </summary>
    public async Task<DeviceResponse> RegisterAsync(
        Guid userId, Guid? sessionId, DevicePlatform platform, string token, CancellationToken ct)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return await db.InTransactionAsync(async c =>
        {
            db.ChangeTracker.Clear();
            var now = timeProvider.GetUtcNow().UtcDateTime;
            // Serializes registrations of one token, so two requests cannot both insert it.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({Convert.ToHexString(hash)}, 0))", c);
            await RevokeAsync(db.DeviceTokens.Where(d => d.TokenHash == hash && d.UserId != userId), now, c);

            var device = await db.DeviceTokens.FirstOrDefaultAsync(d => d.UserId == userId && d.TokenHash == hash, c);
            var isNew = device is null || device.RevokedAt is not null;
            if (device is null)
            {
                device = new DeviceToken { UserId = userId, TokenHash = hash };
                db.DeviceTokens.Add(device);
            }

            device.Token = token;
            device.Platform = platform;
            device.SessionId = sessionId;
            device.LastSeenAt = now;
            device.RevokedAt = null;
            if (isNew)
            {
                audit.Add(RegisteredAction, EntityName, device.Id.ToString(), userId, new { platform = platform.ToString() });
            }

            await db.SaveChangesAsync(c);

            var surplus = await db.DeviceTokens.Where(d => d.UserId == userId && d.RevokedAt == null)
                .OrderByDescending(d => d.LastSeenAt).ThenByDescending(d => d.Id).Skip(MaxActivePerUser).Select(d => d.Id)
                .ToListAsync(c);
            if (surplus.Count > 0)
            {
                await RevokeAsync(db.DeviceTokens.Where(d => surplus.Contains(d.Id)), now, c);
            }

            return ToResponse(device, sessionId);
        }, ct);
    }

    public async Task<IReadOnlyList<DeviceResponse>> ListAsync(Guid userId, Guid? sessionId, CancellationToken ct)
    {
        var devices = await db.DeviceTokens.AsNoTracking().Where(d => d.UserId == userId && d.RevokedAt == null)
            .OrderByDescending(d => d.LastSeenAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        return [.. devices.Select(d => ToResponse(d, sessionId))];
    }

    /// <summary>404 for a device that does not exist, is already revoked or belongs to someone else.</summary>
    public async Task RemoveAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var revoked = await RevokeAsync(db.DeviceTokens.Where(d => d.Id == id && d.UserId == userId), now, ct);
        if (revoked == 0)
        {
            throw ProblemException.NotFound("The device does not exist.");
        }

        await audit.WriteAsync(RevokedAction, EntityName, id.ToString(), userId, cancellationToken: ct);
    }

    /// <summary>Revokes the matching active registrations and forgets their tokens.</summary>
    internal static Task<int> RevokeAsync(IQueryable<DeviceToken> devices, DateTime now, CancellationToken ct) =>
        devices.Where(d => d.RevokedAt == null).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.RevokedAt, now)
            .SetProperty(d => d.Token, (string?)null)
            .SetProperty(d => d.UpdatedAt, now), ct);

    private static DeviceResponse ToResponse(DeviceToken d, Guid? sessionId) =>
        new(d.Id, d.Platform, d.CreatedAt, d.LastSeenAt, sessionId is not null && d.SessionId == sessionId);
}
