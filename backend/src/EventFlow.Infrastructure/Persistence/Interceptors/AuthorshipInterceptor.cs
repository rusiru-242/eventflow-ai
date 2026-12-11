using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EventFlow.Infrastructure.Persistence.Interceptors;

/// <summary>Sets <c>created_by</c>/<c>updated_by</c> from <see cref="ICurrentUserAccessor"/> (null = system).</summary>
public sealed class AuthorshipInterceptor(ICurrentUserAccessor currentUser) : SaveChangesInterceptor
{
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
        if (context is null)
        {
            return;
        }

        var userId = currentUser.UserId;
        foreach (var entry in context.ChangeTracker.Entries<IHasAuthors>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedBy ??= userId;
                entry.Entity.UpdatedBy ??= userId;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(e => e.CreatedBy).IsModified = false;
                entry.Entity.UpdatedBy = userId;
            }
        }
    }
}
