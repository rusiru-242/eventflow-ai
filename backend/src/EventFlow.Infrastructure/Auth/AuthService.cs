using System.Net;
using System.Text;
using EventFlow.Application.Common;
using EventFlow.Domain.Access;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Auth;

/// <summary>
/// Account use cases: registration, e-mail confirmation, login, refresh-token rotation, logout, password reset and
/// the current user's own data. Passwords, tokens and hashes are never logged or audited.
/// </summary>
public sealed partial class AuthService(
    EventFlowDbContext db,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    AccessTokenService accessTokens,
    RefreshTokenService refreshTokens,
    SecurityStampValidator stampValidator,
    AuditWriter audit,
    IAccountEmailSender emailSender,
    IOptions<AppLinkOptions> links,
    ILogger<AuthService> logger)
{
    // Verifying against a fixed hash for unknown e-mails keeps the response time similar to a real check.
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString("N")));

    // ---------------------------------------------------------------- registration and confirmation

    public async Task<RegisterResult> RegisterAsync(RegisterCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!emailSender.IsConfigured)
        {
            return new RegisterResult(RegisterOutcome.EmailNotConfigured);
        }

        var email = command.Email.Trim();
        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            // Same answer as a new registration, so the endpoint does not reveal which e-mails have accounts.
            await TrySendAsync(() => emailSender.SendAlreadyRegisteredNoticeAsync(existing.Email!, cancellationToken));
            return new RegisterResult(RegisterOutcome.Accepted);
        }

        ApplicationUser? created = null;
        FieldErrors? errors = null;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            errors = null;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var user = new ApplicationUser { UserName = email, Email = email };
            var result = await userManager.CreateAsync(user, command.Password);
            if (!result.Succeeded)
            {
                errors = ToFieldErrors(result);
                await transaction.RollbackAsync(ct);
                return;
            }

            // Self-registration always creates an Attendee, never another role.
            result = await userManager.AddToRoleAsync(user, ReferenceData.Roles.Attendee);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("The Attendee role is missing. Run the reference seed (docs/NEON_SETUP.md).");
            }

            db.UserProfiles.Add(new UserProfile
            {
                UserId = user.Id,
                FirstName = command.FirstName.Trim(),
                LastName = command.LastName.Trim(),
                TimeZone = string.IsNullOrWhiteSpace(command.TimeZone) ? "UTC" : command.TimeZone.Trim(),
            });
            audit.Add(AuditActions.UserRegistered, AuditWriter.UserEntity, user.Id.ToString(), user.Id,
                new { roles = new[] { ReferenceData.Roles.Attendee } });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            created = user;
        }, cancellationToken);

        if (errors is not null)
        {
            // A concurrent registration with the same e-mail is reported like any other existing account.
            return IsDuplicate(errors)
                ? new RegisterResult(RegisterOutcome.Accepted)
                : new RegisterResult(RegisterOutcome.Invalid, errors);
        }

        await SendConfirmationAsync(created!, cancellationToken);
        return new RegisterResult(RegisterOutcome.Accepted);
    }

    public async Task<bool> ConfirmEmailAsync(Guid userId, string token, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || DecodeToken(token) is not { } decoded)
        {
            return false;
        }

        if (user.EmailConfirmed)
        {
            return true;
        }

        var result = await userManager.ConfirmEmailAsync(user, decoded);
        if (!result.Succeeded)
        {
            return false;
        }

        await audit.WriteAsync(AuditActions.EmailConfirmed, AuditWriter.UserEntity, user.Id.ToString(), user.Id,
            cancellationToken: cancellationToken);
        return true;
    }

    // ---------------------------------------------------------------- login, refresh, logout

    public async Task<LoginResult> LoginAsync(string email, string password, IPAddress? ip, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            new PasswordHasher<ApplicationUser>().VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, password);
            await audit.WriteAsync(AuditActions.LoginFailed, AuditWriter.UserEntity, "unknown", null,
                new { reason = LoginFailureReasons.UnknownUser }, cancellationToken);
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            await FailAsync(user, LoginFailureReasons.LockedOut, cancellationToken);
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        if (!user.EmailConfirmed)
        {
            // SignInManager refuses unconfirmed users before checking the password. Check it here first, so
            // "please confirm your e-mail" is only shown to someone who knows the password.
            if (await userManager.CheckPasswordAsync(user, password))
            {
                await FailAsync(user, LoginFailureReasons.EmailNotConfirmed, cancellationToken);
                return new LoginResult(LoginOutcome.EmailNotConfirmed);
            }

            await userManager.AccessFailedAsync(user);
            await FailAsync(user, LoginFailureReasons.WrongPassword, cancellationToken,
                lockedNow: await userManager.IsLockedOutAsync(user));
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await FailAsync(user, LoginFailureReasons.WrongPassword, cancellationToken, lockedNow: result.IsLockedOut);
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var session = await CreateSessionAsync(user.Id, familyId: null, ip, cancellationToken);
        await audit.WriteAsync(AuditActions.LoginSucceeded, AuditWriter.UserEntity, user.Id.ToString(), user.Id,
            cancellationToken: cancellationToken);
        return new LoginResult(LoginOutcome.Succeeded, session);
    }

    /// <summary>Rotates the refresh token and issues a new access token. Null means 401.</summary>
    public async Task<AuthSession?> RefreshAsync(string? refreshToken, IPAddress? ip, CancellationToken cancellationToken = default)
    {
        var rotation = await refreshTokens.RotateAsync(refreshToken, ip, cancellationToken);
        if (rotation.Failure == RefreshFailure.ReuseDetected)
        {
            LogReuseDetected(logger, rotation.UserId!.Value, rotation.FamilyId!.Value);
            await audit.WriteAsync(AuditActions.RefreshReuseDetected, AuditWriter.UserEntity, rotation.UserId.Value.ToString(),
                rotation.UserId, new { familyId = rotation.FamilyId }, cancellationToken);
            return null;
        }

        if (!rotation.Succeeded)
        {
            return null;
        }

        var userId = rotation.UserId!.Value;
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || await userManager.IsLockedOutAsync(user))
        {
            await refreshTokens.RevokeFamilyAsync(rotation.FamilyId!.Value, RevokeReasons.AdminRevoked, cancellationToken);
            return null;
        }

        var (accessToken, accessExpires) = await CreateAccessTokenAsync(user, rotation.FamilyId!.Value, cancellationToken);
        return new AuthSession(accessToken, accessExpires, rotation.Token!, rotation.ExpiresAt!.Value);
    }

    /// <summary>Revokes the family of the presented refresh token (this device's session) if it belongs to the user.</summary>
    public async Task LogoutAsync(Guid userId, string? refreshToken, CancellationToken cancellationToken = default)
    {
        var family = await refreshTokens.FindFamilyAsync(refreshToken, cancellationToken);
        if (family is { } f && f.UserId == userId)
        {
            await refreshTokens.RevokeFamilyAsync(f.FamilyId, RevokeReasons.Logout, cancellationToken);
        }

        await audit.WriteAsync(AuditActions.Logout, AuditWriter.UserEntity, userId.ToString(), userId,
            new { sessionFound = family is { } g && g.UserId == userId }, cancellationToken);
    }

    /// <summary>Revokes every refresh token of the user and invalidates their access tokens (new security stamp).</summary>
    public async Task<bool> LogoutAllAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return false;
        }

        var revoked = await refreshTokens.RevokeAllForUserAsync(userId, RevokeReasons.LogoutAll, cancellationToken);
        await userManager.UpdateSecurityStampAsync(user);
        stampValidator.Invalidate(userId);
        await audit.WriteAsync(AuditActions.LogoutAll, AuditWriter.UserEntity, userId.ToString(), userId,
            new { revokedSessions = revoked }, cancellationToken);
        return true;
    }

    // ---------------------------------------------------------------- passwords

    /// <summary>Always succeeds from the caller's point of view (no user enumeration).</summary>
    public async Task ForgotPasswordAsync(string email, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user is null || !user.EmailConfirmed)
        {
            return;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var link = BuildLink("reset-password", user.Id, token);
        await TrySendAsync(() => emailSender.SendPasswordResetLinkAsync(user.Email!, link, cancellationToken));
    }

    public async Task<OperationResult> ResetPasswordAsync(
        Guid userId, string token, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        var decoded = DecodeToken(token);
        if (user is null || decoded is null)
        {
            return OperationResult.Invalid(FieldErrors.Of("token", "The reset link is invalid or has expired."));
        }

        var result = await userManager.ResetPasswordAsync(user, decoded, newPassword);
        if (!result.Succeeded)
        {
            var errors = ToFieldErrors(result);
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                errors = FieldErrors.Of("token", "The reset link is invalid or has expired.");
            }

            return OperationResult.Invalid(errors);
        }

        await AfterCredentialsChangedAsync(user.Id, cancellationToken);
        await audit.WriteAsync(AuditActions.PasswordReset, AuditWriter.UserEntity, user.Id.ToString(), user.Id,
            cancellationToken: cancellationToken);
        return OperationResult.Success;
    }

    public async Task<OperationResult> ChangePasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return OperationResult.NotFound("The user does not exist.");
        }

        var result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            var errors = ToFieldErrors(result);
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch)))
            {
                errors = FieldErrors.Of("currentPassword", "The current password is not correct.");
            }

            return OperationResult.Invalid(errors);
        }

        await AfterCredentialsChangedAsync(user.Id, cancellationToken);
        await audit.WriteAsync(AuditActions.PasswordChanged, AuditWriter.UserEntity, user.Id.ToString(), user.Id,
            cancellationToken: cancellationToken);
        return OperationResult.Success;
    }

    // ---------------------------------------------------------------- the current user

    public async Task<MeResult?> GetMeAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.Email })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var profile = await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        var (roles, permissions) = await LoadAccessAsync(userId, cancellationToken);
        return new MeResult(user.Id, user.Email!, profile?.FirstName ?? string.Empty, profile?.LastName ?? string.Empty,
            profile?.TimeZone ?? "UTC", roles, permissions);
    }

    public async Task<bool> UpdateProfileAsync(Guid userId, ProfileUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            return false;
        }

        var profile = await db.UserProfiles.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            profile = new UserProfile { UserId = userId, FirstName = update.FirstName, LastName = update.LastName };
            db.UserProfiles.Add(profile);
        }

        profile.FirstName = update.FirstName.Trim();
        profile.LastName = update.LastName.Trim();
        profile.TimeZone = update.TimeZone.Trim();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    // ---------------------------------------------------------------- shared helpers

    /// <summary>Role names and permission codes of a user, from the database (not from a token).</summary>
    public async Task<(IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions)> LoadAccessAsync(
        Guid userId, CancellationToken cancellationToken = default)
    {
        var roles = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           where ur.UserId == userId
                           select r.Name!).ToListAsync(cancellationToken);

        var permissions = await (from ur in db.UserRoles
                                 join rp in db.RolePermissions on ur.RoleId equals rp.RoleId
                                 join p in db.Permissions on rp.PermissionId equals p.Id
                                 where ur.UserId == userId
                                 select p.Code).Distinct().ToListAsync(cancellationToken);

        return ([.. roles.Order(StringComparer.Ordinal)], [.. permissions.Order(StringComparer.Ordinal)]);
    }

    private async Task<AuthSession> CreateSessionAsync(Guid userId, Guid? familyId, IPAddress? ip, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException("The user disappeared during login.");
        var (refreshToken, entity) = await refreshTokens.IssueAsync(userId, familyId, ip, cancellationToken);
        var (accessToken, accessExpires) = await CreateAccessTokenAsync(user, entity.FamilyId, cancellationToken);
        return new AuthSession(accessToken, accessExpires, refreshToken, new DateTimeOffset(entity.ExpiresAt, TimeSpan.Zero));
    }

    private async Task<(string Token, DateTimeOffset ExpiresAt)> CreateAccessTokenAsync(
        ApplicationUser user, Guid sessionId, CancellationToken cancellationToken)
    {
        var (roles, permissions) = await LoadAccessAsync(user.Id, cancellationToken);
        var profile = await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user.Id, cancellationToken);
        var name = profile is null ? user.Email! : $"{profile.FirstName} {profile.LastName}".Trim();
        return accessTokens.Create(new AccessTokenSubject(user.Id, user.Email!, name, user.SecurityStamp, roles, permissions, sessionId));
    }

    /// <summary>After a password change or reset: every session ends (the stamp was already rotated by Identity).</summary>
    private async Task AfterCredentialsChangedAsync(Guid userId, CancellationToken cancellationToken)
    {
        await refreshTokens.RevokeAllForUserAsync(userId, RevokeReasons.CredentialsChanged, cancellationToken);
        stampValidator.Invalidate(userId);
    }

    private async Task FailAsync(ApplicationUser user, string reason, CancellationToken cancellationToken, bool lockedNow = false)
    {
        audit.Add(AuditActions.LoginFailed, AuditWriter.UserEntity, user.Id.ToString(), null, new { reason });
        if (lockedNow)
        {
            audit.Add(AuditActions.LockedOut, AuditWriter.UserEntity, user.Id.ToString(), null,
                new { lockoutEnd = user.LockoutEnd });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>E-mails the confirmation link (registration, and staff accounts created by an administrator).</summary>
    internal async Task SendConfirmationAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var link = BuildLink("confirm-email", user.Id, token);
        await TrySendAsync(() => emailSender.SendConfirmationLinkAsync(user.Email!, link, cancellationToken));
    }

    private Uri BuildLink(string page, Guid userId, string token)
    {
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var baseUrl = links.Value.PublicWebUrl.TrimEnd('/');
        return new Uri($"{baseUrl}/{page}?userId={userId}&token={encoded}");
    }

    private static string? DecodeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task TrySendAsync(Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TimeoutException)
        {
            LogEmailFailed(logger, ex);
        }
    }

    private static bool IsDuplicate(FieldErrors errors) => errors.ContainsKey(DuplicateKey);

    private const string DuplicateKey = "duplicate";

    private static FieldErrors ToFieldErrors(IdentityResult result)
    {
        var errors = new FieldErrors();
        foreach (var group in result.Errors.GroupBy(e => e.Code switch
                 {
                     nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName) => DuplicateKey,
                     _ when e.Code.StartsWith("Password", StringComparison.Ordinal) => "password",
                     _ => "email",
                 }))
        {
            errors[group.Key] = [.. group.Select(e => e.Description)];
        }

        return errors;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh-token reuse detected for user {UserId}, family {FamilyId}: the family was revoked")]
    private static partial void LogReuseDetected(ILogger logger, Guid userId, Guid familyId);

    [LoggerMessage(Level = LogLevel.Error, Message = "An account e-mail could not be sent")]
    private static partial void LogEmailFailed(ILogger logger, Exception exception);
}
