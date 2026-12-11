using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Skeleton audit trail: writes one <c>audit_logs</c> row per added/modified/deleted entity.
/// DISABLED by default (<c>Persistence:AuditEnabled</c>); Phase 03 enables it once a real current user exists.
/// Secrets, hashes, tokens and ticket codes are never written.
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
            .Where(e => e.Entity is not AuditLog && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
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
