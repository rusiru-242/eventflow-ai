using EventFlow.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EventFlow.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Rejects non-UTC <see cref="DateTime"/> values before they reach timestamptz columns (decision Q17).
/// Throws <see cref="InvalidOperationException"/> naming the entity and property, never the value.
/// </summary>
public sealed class UtcDateTimeInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Validate(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Validate(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public static void Validate(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var property in entry.Properties)
            {
                if (entry.State == EntityState.Modified && !property.IsModified)
                {
                    continue;
                }

                if (!IsUtc(property.CurrentValue))
                {
                    throw new InvalidOperationException(
                        $"{entry.Metadata.ClrType.Name}.{property.Metadata.Name} must be a UTC DateTime (DateTimeKind.Utc).");
                }
            }
        }
    }

    private static bool IsUtc(object? value) => value switch
    {
        DateTime dateTime => dateTime.Kind == DateTimeKind.Utc,
        DateTimeOffset offset => offset.Offset == TimeSpan.Zero,
        TimeWindow window => window.Start.Kind == DateTimeKind.Utc && window.End.Kind == DateTimeKind.Utc,
        _ => true,
    };

    internal static IEnumerable<PropertyEntry> ChangedProperties(EntityEntry entry) =>
        entry.Properties.Where(p => entry.State == EntityState.Added || p.IsModified);
}
