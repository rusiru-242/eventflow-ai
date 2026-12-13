using System.Text.Json;
using EventFlow.Domain.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;

namespace EventFlow.Infrastructure.Auth;

/// <summary>Explicit security audit events (in addition to the generic row-change audit trail).</summary>
public static class AuditActions
{
    public const string UserRegistered = "user.registered";
    public const string EmailConfirmed = "user.email_confirmed";
    public const string LoginSucceeded = "auth.login_succeeded";
    public const string LoginFailed = "auth.login_failed";
    public const string LockedOut = "auth.locked_out";
    public const string RefreshReuseDetected = "auth.refresh_reuse_detected";
    public const string Logout = "auth.logout";
    public const string LogoutAll = "auth.logout_all";
    public const string PasswordChanged = "user.password_changed";
    public const string PasswordReset = "user.password_reset";
    public const string RolesChanged = "user.roles_changed";
    public const string UserLocked = "user.locked";
    public const string UserUnlocked = "user.unlocked";
    public const string RolePermissionsChanged = "role.permissions_changed";
    public const string UserCreatedByAdmin = "user.created_by_admin";
}

/// <summary>Reason categories for <see cref="AuditActions.LoginFailed"/>. Never the password or the attempted value.</summary>
public static class LoginFailureReasons
{
    public const string UnknownUser = "unknown_user";
    public const string WrongPassword = "wrong_password";
    public const string LockedOut = "locked_out";
    public const string EmailNotConfirmed = "email_not_confirmed";
}

/// <summary>
/// Adds <c>audit_logs</c> rows for security events. Callers pass only non-secret details: ids, role names,
/// permission codes, reason categories. Tokens, hashes and passwords never reach this class.
/// </summary>
public sealed class AuditWriter(EventFlowDbContext db, IHttpContextAccessor httpContextAccessor, TimeProvider timeProvider)
{
    public const string UserEntity = "User";
    public const string RoleEntity = "Role";

    /// <summary>Adds the row to the context; it is written by the caller's next SaveChanges.</summary>
    public void Add(string action, string entityType, string entityId, Guid? actorId, object? details = null)
    {
        var http = httpContextAccessor.HttpContext;
        db.AuditLogs.Add(new AuditLog
        {
            OccurredAt = timeProvider.GetUtcNow().UtcDateTime,
            ActorId = actorId,
            ActorType = actorId is null ? ActorType.System : ActorType.User,
            Action = action,
            EntityType = entityType,
            EntityId = entityId.Length <= 100 ? entityId : entityId[..100],
            Changes = details is null ? "{}" : JsonSerializer.Serialize(details, JsonOptions),
            IpAddress = http?.Connection.RemoteIpAddress,
            CorrelationId = http?.TraceIdentifier,
        });
    }

    /// <summary>Adds the row and saves at once.</summary>
    public async Task WriteAsync(
        string action, string entityType, string entityId, Guid? actorId, object? details = null,
        CancellationToken cancellationToken = default)
    {
        Add(action, entityType, entityId, actorId, details);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
