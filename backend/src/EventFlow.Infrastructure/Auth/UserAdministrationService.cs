using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Access;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Auth;

public sealed record UserSummary(
    Guid Id, string Email, string FirstName, string LastName, bool EmailConfirmed, bool IsLockedOut,
    DateTimeOffset? LockoutEnd, IReadOnlyList<string> Roles);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record RoleSummary(Guid Id, string Name, string? Description, bool IsSystem, int PermissionCount, int UserCount);

public sealed record PermissionInfo(string Code, string Module, string Description);

public sealed record RolePermissions(Guid RoleId, string RoleName, IReadOnlyList<string> Permissions);

/// <summary>
/// Administration of users, roles and role permissions. Safety rules: an administrator cannot remove their own
/// SystemAdministrator role or lock themselves out, and the system never ends up with zero active administrators.
/// Changes that affect a user's access rotate their security stamp; role and lockout changes also end their sessions.
/// </summary>
public sealed class UserAdministrationService(
    EventFlowDbContext db,
    UserManager<ApplicationUser> userManager,
    RefreshTokenService refreshTokens,
    SecurityStampValidator stampValidator,
    AuditWriter audit,
    AuthService auth,
    IAccountEmailSender emailSender,
    TimeProvider timeProvider)
{
    /// <summary>Serializes changes that could remove the last administrator (pg_advisory_xact_lock key).</summary>
    private const long AdminChangeLockKey = 7_303_000_003;

    /// <summary>
    /// Users whose cached security stamp must be dropped once the transaction has committed. (Dropping it earlier
    /// would let a concurrent request cache the old stamp again until the transaction ends.)
    /// </summary>
    private readonly HashSet<Guid> _staleStamps = [];

    // ---------------------------------------------------------------- users

    public async Task<PagedResult<UserSummary>> ListUsersAsync(
        int page, int pageSize, string? search, string? role = null, bool? locked = null, CancellationToken cancellationToken = default)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(role))
        {
            var members = from ur in db.UserRoles
                          join r in db.Roles on ur.RoleId equals r.Id
                          where r.Name == role
                          select ur.UserId;
            query = query.Where(u => members.Contains(u.Id));
        }

        if (locked is { } isLocked)
        {
            var at = timeProvider.GetUtcNow();
            query = isLocked
                ? query.Where(u => u.LockoutEnd != null && u.LockoutEnd > at)
                : query.Where(u => u.LockoutEnd == null || u.LockoutEnd <= at);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var pattern = "%" + term.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%";
            var profileMatches = db.UserProfiles.Where(p =>
                EF.Functions.ILike(p.FirstName, pattern) || EF.Functions.ILike(p.LastName, pattern)).Select(p => p.UserId);
            query = query.Where(u => EF.Functions.ILike(u.Email!, pattern) || profileMatches.Contains(u.Id));
        }

        var total = await query.CountAsync(cancellationToken);
        var users = await query.OrderBy(u => u.Email)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new { u.Id, u.Email, u.EmailConfirmed, u.LockoutEnd })
            .ToListAsync(cancellationToken);

        var ids = users.Select(u => u.Id).ToList();
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, cancellationToken);
        var roles = await RolesByUserAsync(ids, cancellationToken);
        var now = timeProvider.GetUtcNow();

        var items = users.Select(u => new UserSummary(
            u.Id, u.Email!, profiles.GetValueOrDefault(u.Id)?.FirstName ?? string.Empty,
            profiles.GetValueOrDefault(u.Id)?.LastName ?? string.Empty, u.EmailConfirmed,
            u.LockoutEnd is { } end && end > now, u.LockoutEnd, roles.GetValueOrDefault(u.Id) ?? [])).ToList();

        return new PagedResult<UserSummary>(items, page, pageSize, total);
    }

    public async Task<UserSummary?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var page = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.Email, u.EmailConfirmed, u.LockoutEnd })
            .SingleOrDefaultAsync(cancellationToken);
        if (page is null)
        {
            return null;
        }

        var profile = await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        var roles = await RolesByUserAsync([userId], cancellationToken);
        return new UserSummary(page.Id, page.Email!, profile?.FirstName ?? string.Empty, profile?.LastName ?? string.Empty,
            page.EmailConfirmed, page.LockoutEnd is { } end && end > timeProvider.GetUtcNow(), page.LockoutEnd,
            roles.GetValueOrDefault(userId) ?? []);
    }

    /// <summary>
    /// Creates a staff account with no password and sends the confirmation e-mail. The person confirms the address and
    /// then chooses a password with "Forgot password"; an administrator never sets or sees one.
    /// </summary>
    public async Task<UserSummary> CreateStaffAsync(
        Guid actorId, string email, string firstName, string lastName, IReadOnlyCollection<string> roleNames,
        CancellationToken cancellationToken = default)
    {
        if (!emailSender.IsConfigured)
        {
            throw new ProblemException(503, ProblemTypes.EmailNotConfigured,
                "E-mail delivery is not configured, so the new user could not confirm the account.");
        }

        var address = email.Trim();
        var target = roleNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var known = await db.Roles.AsNoTracking().Select(r => r.Name!).ToListAsync(cancellationToken);
        var unknown = target.Where(r => !known.Contains(r, StringComparer.Ordinal)).ToList();
        if (unknown.Count > 0)
        {
            throw ProblemException.Validation("roles", $"Unknown role(s): {string.Join(", ", unknown)}.");
        }

        ApplicationUser? created = null;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (await userManager.FindByEmailAsync(address) is not null)
            {
                throw ProblemException.Conflict(ProblemTypes.EmailTaken, "An account with this e-mail address already exists.");
            }

            var user = new ApplicationUser { UserName = address, Email = address };
            var result = await userManager.CreateAsync(user);
            if (!result.Succeeded)
            {
                throw ProblemException.Validation("email", "The e-mail address is not valid.");
            }

            Check(await userManager.AddToRolesAsync(user, target));
            db.UserProfiles.Add(new UserProfile
            {
                UserId = user.Id, FirstName = firstName.Trim(), LastName = lastName.Trim(), TimeZone = "UTC",
            });
            audit.Add(AuditActions.UserCreatedByAdmin, AuditWriter.UserEntity, user.Id.ToString(), actorId, new { roles = target });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            created = user;
        }, cancellationToken);

        await auth.SendConfirmationAsync(created!, cancellationToken);
        return (await GetUserAsync(created!.Id, cancellationToken))!;
    }

    public Task<OperationResult> SetRolesAsync(
        Guid actorId, Guid userId, IReadOnlyCollection<string> roleNames, CancellationToken cancellationToken = default) =>
        InAdminTransactionAsync(async ct =>
        {
            var user = await userManager.FindByIdAsync(userId.ToString());
            if (user is null)
            {
                return OperationResult.NotFound("The user does not exist.");
            }

            var known = await db.Roles.AsNoTracking().Select(r => r.Name!).ToListAsync(ct);
            var unknown = roleNames.Where(r => !known.Contains(r, StringComparer.Ordinal)).ToList();
            if (unknown.Count > 0)
            {
                return OperationResult.Invalid(FieldErrors.Of("roles", $"Unknown role(s): {string.Join(", ", unknown)}."));
            }

            var target = roleNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var current = (await userManager.GetRolesAsync(user)).Order(StringComparer.Ordinal).ToList();
            var removesAdmin = current.Contains(ReferenceData.Roles.SystemAdministrator) &&
                               !target.Contains(ReferenceData.Roles.SystemAdministrator);

            if (removesAdmin && userId == actorId)
            {
                return OperationResult.Conflict("You cannot remove your own SystemAdministrator role.");
            }

            if (removesAdmin && await IsLastActiveAdministratorAsync(userId, ct))
            {
                return OperationResult.Conflict("This change would leave the system without an active administrator.");
            }

            if (current.SequenceEqual(target, StringComparer.Ordinal))
            {
                return OperationResult.Success;
            }

            Check(await userManager.RemoveFromRolesAsync(user, current.Except(target, StringComparer.Ordinal)));
            Check(await userManager.AddToRolesAsync(user, target.Except(current, StringComparer.Ordinal)));
            await EndSessionsAsync(user, ct);
            audit.Add(AuditActions.RolesChanged, AuditWriter.UserEntity, userId.ToString(), actorId,
                new { from = current, to = target });
            await db.SaveChangesAsync(ct);
            return OperationResult.Success;
        }, cancellationToken);

    public Task<OperationResult> LockAsync(Guid actorId, Guid userId, CancellationToken cancellationToken = default) =>
        InAdminTransactionAsync(async ct =>
        {
            if (userId == actorId)
            {
                return OperationResult.Conflict("You cannot lock yourself out.");
            }

            var user = await userManager.FindByIdAsync(userId.ToString());
            if (user is null)
            {
                return OperationResult.NotFound("The user does not exist.");
            }

            if (await userManager.IsInRoleAsync(user, ReferenceData.Roles.SystemAdministrator) &&
                await IsLastActiveAdministratorAsync(userId, ct))
            {
                return OperationResult.Conflict("This change would leave the system without an active administrator.");
            }

            Check(await userManager.SetLockoutEnabledAsync(user, true));
            Check(await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue));
            await EndSessionsAsync(user, ct);
            audit.Add(AuditActions.UserLocked, AuditWriter.UserEntity, userId.ToString(), actorId);
            await db.SaveChangesAsync(ct);
            return OperationResult.Success;
        }, cancellationToken);

    public async Task<OperationResult> UnlockAsync(Guid actorId, Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return OperationResult.NotFound("The user does not exist.");
        }

        Check(await userManager.SetLockoutEndDateAsync(user, null));
        Check(await userManager.ResetAccessFailedCountAsync(user));
        stampValidator.Invalidate(userId);
        await audit.WriteAsync(AuditActions.UserUnlocked, AuditWriter.UserEntity, userId.ToString(), actorId,
            cancellationToken: cancellationToken);
        return OperationResult.Success;
    }

    // ---------------------------------------------------------------- roles and permissions

    public async Task<IReadOnlyList<RoleSummary>> ListRolesAsync(CancellationToken cancellationToken = default)
    {
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                r.IsSystem,
                Permissions = db.RolePermissions.Count(rp => rp.RoleId == r.Id),
                Users = db.UserRoles.Count(ur => ur.RoleId == r.Id),
            })
            .ToListAsync(cancellationToken);
        return [.. roles.Select(r => new RoleSummary(r.Id, r.Name!, r.Description, r.IsSystem, r.Permissions, r.Users))];
    }

    public async Task<IReadOnlyList<PermissionInfo>> ListPermissionsAsync(CancellationToken cancellationToken = default) =>
        await db.Permissions.AsNoTracking().OrderBy(p => p.Module).ThenBy(p => p.Code)
            .Select(p => new PermissionInfo(p.Code, p.Module, p.Description))
            .ToListAsync(cancellationToken);

    public async Task<RolePermissions?> GetRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roleId, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var codes = await (from rp in db.RolePermissions
                           join p in db.Permissions on rp.PermissionId equals p.Id
                           where rp.RoleId == roleId
                           orderby p.Code
                           select p.Code).ToListAsync(cancellationToken);
        return new RolePermissions(role.Id, role.Name!, codes);
    }

    public Task<OperationResult> SetRolePermissionsAsync(
        Guid actorId, Guid roleId, IReadOnlyCollection<string> codes, string reason, CancellationToken cancellationToken = default) =>
        InAdminTransactionAsync(async ct =>
        {
            var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roleId, ct);
            if (role is null)
            {
                return OperationResult.NotFound("The role does not exist.");
            }

            var target = codes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var permissions = await db.Permissions.AsNoTracking().ToDictionaryAsync(p => p.Code, p => p.Id, StringComparer.Ordinal, ct);
            var unknown = target.Where(c => !permissions.ContainsKey(c)).ToList();
            if (unknown.Count > 0)
            {
                return OperationResult.Invalid(FieldErrors.Of("permissions", $"Unknown permission(s): {string.Join(", ", unknown)}."));
            }

            var current = await (from rp in db.RolePermissions
                                 join p in db.Permissions on rp.PermissionId equals p.Id
                                 where rp.RoleId == roleId
                                 select p.Code).ToListAsync(ct);
            if (role.Name == ReferenceData.Roles.SystemAdministrator && current.Except(target, StringComparer.Ordinal).Any())
            {
                return OperationResult.Conflict("The SystemAdministrator role's permissions cannot be reduced.");
            }

            var added = target.Except(current, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var removed = current.Except(target, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (added.Count == 0 && removed.Count == 0)
            {
                return OperationResult.Success;
            }

            var removedIds = removed.Select(c => permissions[c]).ToList();
            await db.RolePermissions.Where(rp => rp.RoleId == roleId && removedIds.Contains(rp.PermissionId)).ExecuteDeleteAsync(ct);
            db.RolePermissions.AddRange(added.Select(c => new RolePermission { RoleId = roleId, PermissionId = permissions[c] }));
            audit.Add(AuditActions.RolePermissionsChanged, AuditWriter.RoleEntity, roleId.ToString(), actorId,
                new { role = role.Name, added, removed, reason = reason.Trim() });
            await db.SaveChangesAsync(ct);

            // Access tokens carry permissions: outdate the tokens of everyone with this role, so their next refresh
            // picks up the new set. Their sessions stay valid.
            var memberIds = await db.UserRoles.Where(ur => ur.RoleId == roleId).Select(ur => ur.UserId).ToListAsync(ct);
            foreach (var memberId in memberIds)
            {
                var member = await userManager.FindByIdAsync(memberId.ToString());
                if (member is not null)
                {
                    Check(await userManager.UpdateSecurityStampAsync(member));
                    _staleStamps.Add(memberId);
                }
            }

            return OperationResult.Success;
        }, cancellationToken);

    // ---------------------------------------------------------------- helpers

    private async Task<OperationResult> InAdminTransactionAsync(
        Func<CancellationToken, Task<OperationResult>> work, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            _staleStamps.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AdminChangeLockKey})", ct);
            var result = await work(ct);
            if (result.Outcome == OperationOutcome.Succeeded)
            {
                await transaction.CommitAsync(ct);
                foreach (var userId in _staleStamps)
                {
                    stampValidator.Invalidate(userId);
                }
            }
            else
            {
                await transaction.RollbackAsync(ct);
            }

            return result;
        }, cancellationToken);
    }

    /// <summary>True if no OTHER user is an active (confirmed, not locked out) SystemAdministrator.</summary>
    private async Task<bool> IsLastActiveAdministratorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var others = await (from ur in db.UserRoles
                            join r in db.Roles on ur.RoleId equals r.Id
                            join u in db.Users on ur.UserId equals u.Id
                            where r.Name == ReferenceData.Roles.SystemAdministrator && u.Id != userId && u.EmailConfirmed &&
                                  (u.LockoutEnd == null || u.LockoutEnd <= now)
                            select u.Id).AnyAsync(cancellationToken);
        return !others;
    }

    /// <summary>A role change or lockout: new security stamp (old access tokens die) and every refresh token revoked.</summary>
    private async Task EndSessionsAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        Check(await userManager.UpdateSecurityStampAsync(user));
        await refreshTokens.RevokeAllForUserAsync(user.Id, RevokeReasons.AdminRevoked, cancellationToken);
        _staleStamps.Add(user.Id);
    }

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> RolesByUserAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var rows = await (from ur in db.UserRoles
                          join r in db.Roles on ur.RoleId equals r.Id
                          where userIds.Contains(ur.UserId)
                          select new { ur.UserId, r.Name }).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(r => r.Name!).Order(StringComparer.Ordinal)]);
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "An Identity operation failed: " + string.Join("; ", result.Errors.Select(e => e.Code)));
        }
    }
}
