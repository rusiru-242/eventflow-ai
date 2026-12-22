using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Access;
using EventFlow.Domain.Common;
using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Generic audit trail: writes one <c>audit_logs</c> row per added/modified/deleted entity, attributed to the current
/// user. Enabled by <c>Persistence:AuditEnabled</c> (on for the API since Phase 03; off for seeding and tests that
/// build services directly). Secrets, hashes, tokens and ticket codes are never written. Security records (refresh
/// tokens, Identity user tokens) are covered by explicit audit events instead (Auth/AuditWriter).
/// </summary>
public sealed class AuditInterceptor(
    IOptions<PersistenceOptions> options,
    ICurrentUserAccessor currentUser,
    TimeProvider timeProvider) : SaveChangesInterceptor
{
    private static readonly HashSet<string> SensitiveProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash", "SecurityStamp", "ConcurrencyStamp", "TokenHash", "Token", "Code", "Value",
        "RequestHash", "ResponseBody", "Arguments", "Payload", "RowVersion",
    };

    // Device registrations are audited explicitly (DeviceService): refreshing last_seen_at is not worth a row.
    // Delivery records are not business state: the outbox (written with each business change, then marked processed by
    // the dispatcher) and in-app notifications (created by the dispatcher, marked read by their owner). Auditing them
    // would add a row for every message and every click and copy notification text into the audit log.
    private static readonly HashSet<Type> ExcludedEntities =
        [typeof(RefreshToken), typeof(ApplicationUserToken), typeof(OutboxMessage), typeof(Notification), typeof(DeviceToken), typeof(Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey)];  // key material must never reach the audit log

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Apply(DbContext? context)
    {
        if (context is null || !options.Value.AuditEnabled)
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is not AuditLog && !ExcludedEntities.Contains(e.Metadata.ClrType) &&
                        e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        foreach (var entry in entries)
        {
            context.Add(new AuditLog
            {
                OccurredAt = now,
                ActorId = currentUser.UserId,
                ActorType = currentUser.UserId is null ? ActorType.System : ActorType.User,
                Action = $"{entry.Metadata.ClrType.Name}.{entry.State}",
                EntityType = entry.Metadata.ClrType.Name,
                EntityId = KeyOf(entry),
                Changes = DescribeChanges(entry),
            });
        }
    }

    private static string KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        var values = key?.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString() ?? string.Empty) ?? [];
        var joined = string.Join("|", values);
        return joined.Length <= 100 ? joined : joined[..100];
    }

    private static string DescribeChanges(EntityEntry entry)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var property in UtcDateTimeInterceptor.ChangedProperties(entry))
        {
            if (SensitiveProperties.Contains(property.Metadata.Name))
            {
                continue;
            }

            changes[property.Metadata.Name] = entry.State == EntityState.Added
                ? new { to = property.CurrentValue?.ToString() }
                : new { from = property.OriginalValue?.ToString(), to = property.CurrentValue?.ToString() };
        }

        return JsonSerializer.Serialize(changes);
    }
}
