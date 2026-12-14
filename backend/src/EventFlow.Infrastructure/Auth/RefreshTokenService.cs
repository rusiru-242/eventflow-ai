using System.Net;
using EventFlow.Domain.Access;
using EventFlow.Infrastructure.Notifications;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Auth;

public static class RevokeReasons
{
    public const string Rotated = "Rotated";
    public const string ReuseDetected = "ReuseDetected";
    public const string Logout = "Logout";
    public const string LogoutAll = "LogoutAll";
    public const string CredentialsChanged = "CredentialsChanged";
    public const string AdminRevoked = "AdminRevoked";
}

public enum RefreshFailure
{
    None,
    NotFound,
    Expired,
    ReuseDetected,
}

/// <summary>Result of presenting a refresh token. <see cref="Token"/> is the new raw token (only on success).</summary>
public sealed record RotationResult(
    RefreshFailure Failure, Guid? UserId = null, Guid? FamilyId = null, string? Token = null, DateTimeOffset? ExpiresAt = null)
{
    public bool Succeeded => Failure == RefreshFailure.None;
}

/// <summary>
/// Opaque refresh tokens (docs/DATABASE_DESIGN.md §5.6): 256-bit random, stored only as SHA-256, 14-day lifetime,
/// rotated on every use. Presenting a token that was already revoked means it was copied: the whole family
/// (every token descended from the same login) is revoked.
/// </summary>
public sealed class RefreshTokenService(EventFlowDbContext db, IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    /// <summary>Creates a token for a new login (new family) or for a rotation (existing family). Saves immediately.</summary>
    public async Task<(string Token, RefreshToken Entity)> IssueAsync(
        Guid userId, Guid? familyId, IPAddress? ip, CancellationToken cancellationToken = default)
    {
        var (token, entity) = NewToken(userId, familyId ?? Guid.CreateVersion7(), ip);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return (token, entity);
    }

    /// <summary>Rotates a token: the old one is revoked (conditional UPDATE) and replaced by a new one.</summary>
    public async Task<RotationResult> RotateAsync(string? presented, IPAddress? ip, CancellationToken cancellationToken = default)
    {
        if (!TokenHashing.LooksLikeRefreshToken(presented))
        {
            return new RotationResult(RefreshFailure.NotFound);
        }

        var hash = TokenHashing.HashRefreshToken(presented!);
        var current = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.Id, t.UserId, t.FamilyId, t.ExpiresAt, t.RevokedAt })
            .SingleOrDefaultAsync(cancellationToken);

        if (current is null)
        {
            return new RotationResult(RefreshFailure.NotFound);
        }

        if (current.RevokedAt is not null)
        {
            await RevokeFamilyAsync(current.FamilyId, RevokeReasons.ReuseDetected, cancellationToken);
            return new RotationResult(RefreshFailure.ReuseDetected, current.UserId, current.FamilyId);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (current.ExpiresAt <= now)
        {
            return new RotationResult(RefreshFailure.Expired, current.UserId, current.FamilyId);
        }

        // Insert the successor, then revoke the presented token only if it is still active. Zero affected rows
        // means another request rotated it first (a copy is in use): treat that as reuse, too.
        var strategy = db.Database.CreateExecutionStrategy();
        var outcome = await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var (token, successor) = NewToken(current.UserId, current.FamilyId, ip);
            db.RefreshTokens.Add(successor);
            await db.SaveChangesAsync(ct);

            var revoked = await db.RefreshTokens
                .Where(t => t.Id == current.Id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokeReason, RevokeReasons.Rotated)
                    .SetProperty(t => t.ReplacedByTokenId, successor.Id)
                    .SetProperty(t => t.UpdatedAt, now), ct);

            if (revoked == 0)
            {
                await transaction.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return (Token: (string?)null, Expires: (DateTime?)null);
            }

            await transaction.CommitAsync(ct);
            return (Token: token, Expires: successor.ExpiresAt);
        }, cancellationToken);

        if (outcome.Token is null)
        {
            await RevokeFamilyAsync(current.FamilyId, RevokeReasons.ReuseDetected, cancellationToken);
            return new RotationResult(RefreshFailure.ReuseDetected, current.UserId, current.FamilyId);
        }

        return new RotationResult(
            RefreshFailure.None, current.UserId, current.FamilyId, outcome.Token,
            new DateTimeOffset(outcome.Expires!.Value, TimeSpan.Zero));
    }

    /// <summary>The owner and family of a presented token (any state), or null.</summary>
    public async Task<(Guid UserId, Guid FamilyId)?> FindFamilyAsync(string? presented, CancellationToken cancellationToken = default)
    {
        if (!TokenHashing.LooksLikeRefreshToken(presented))
        {
            return null;
        }

        var hash = TokenHashing.HashRefreshToken(presented!);
        var token = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.UserId, t.FamilyId })
            .SingleOrDefaultAsync(cancellationToken);
        return token is null ? null : (token.UserId, token.FamilyId);
    }

    /// <summary>Ends one login session: its refresh tokens and the devices it registered for push.</summary>
    public async Task<int> RevokeFamilyAsync(Guid familyId, string reason, CancellationToken cancellationToken = default)
    {
        await DeviceService.RevokeAsync(db.DeviceTokens.Where(d => d.SessionId == familyId), Now, cancellationToken);
        return await RevokeWhereAsync(db.RefreshTokens.Where(t => t.FamilyId == familyId), reason, cancellationToken);
    }

    /// <summary>Ends every session of a user, and so every push registration.</summary>
    public async Task<int> RevokeAllForUserAsync(Guid userId, string reason, CancellationToken cancellationToken = default)
    {
        await DeviceService.RevokeAsync(db.DeviceTokens.Where(d => d.UserId == userId), Now, cancellationToken);
        return await RevokeWhereAsync(db.RefreshTokens.Where(t => t.UserId == userId), reason, cancellationToken);
    }

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    private Task<int> RevokeWhereAsync(IQueryable<RefreshToken> tokens, string reason, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return tokens.Where(t => t.RevokedAt == null).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.RevokedAt, now)
            .SetProperty(t => t.RevokeReason, reason)
            .SetProperty(t => t.UpdatedAt, now), cancellationToken);
    }

    private (string Token, RefreshToken Entity) NewToken(Guid userId, Guid familyId, IPAddress? ip)
    {
        var (token, hash) = TokenHashing.NewRefreshToken();
        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = hash,
            FamilyId = familyId,
            ExpiresAt = timeProvider.GetUtcNow().UtcDateTime.AddDays(options.Value.RefreshTokenDays),
            CreatedByIp = ip,
        };
        return (token, entity);
    }
}
