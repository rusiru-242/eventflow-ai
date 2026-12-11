using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace EventFlow.Infrastructure.Persistence.Seeding;

/// <param name="IncludeDemo">Also seed demo data (Development only).</param>
/// <param name="EnvironmentName">The host environment; demo data is refused unless it is Development.</param>
/// <param name="DemoUserPassword">Password for every demo user (from <c>Seed:DemoUserPassword</c>); required with demo data.</param>
public sealed record SeedRequest(bool IncludeDemo, string EnvironmentName, string? DemoUserPassword = null);

public sealed record SeedResult(int ReferenceRowsAdded, int DemoRowsAdded);

/// <summary>
/// Runs the reference seed (always) and the demo seed (opt-in, Development only) in one transaction.
/// Idempotent: a second run adds nothing. Concurrent runs are serialised by a transaction-scoped advisory lock.
/// </summary>
public sealed class DatabaseSeeder(EventFlowDbContext db, TimeProvider timeProvider)
{
    /// <summary>Minimum length enforced for <c>Seed:DemoUserPassword</c>.</summary>
    public const int MinimumDemoPasswordLength = 12;

    public async Task<SeedResult> SeedAsync(SeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IncludeDemo)
        {
            EnsureDemoAllowed(request);
        }

        // EnableRetryOnFailure requires user transactions to run inside the execution strategy.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(
            async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('eventflow:seed', 0))", ct);

                var referenceAdded = await new ReferenceDataSeeder(db).SeedAsync(ct);
                var demoAdded = request.IncludeDemo
                    ? await new DemoDataSeeder(db, timeProvider).SeedAsync(request.DemoUserPassword!, ct)
                    : 0;

                await transaction.CommitAsync(ct);
                return new SeedResult(referenceAdded, demoAdded);
            },
            cancellationToken);
    }

    /// <summary>Throws unless demo seeding is allowed. Never includes the password in the message.</summary>
    public static void EnsureDemoAllowed(SeedRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.EnvironmentName, Environments.Development, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Demo data can only be seeded in the Development environment (current: '{request.EnvironmentName}').");
        }

        if (string.IsNullOrWhiteSpace(request.DemoUserPassword))
        {
            throw new InvalidOperationException(
                "Seed:DemoUserPassword is not configured. Set it with " +
                "'dotnet user-secrets set \"Seed:DemoUserPassword\" <value> --project src/EventFlow.Api' (see docs/NEON_SETUP.md).");
        }

        if (request.DemoUserPassword.Length < MinimumDemoPasswordLength)
        {
            throw new InvalidOperationException(
                $"Seed:DemoUserPassword must be at least {MinimumDemoPasswordLength} characters long.");
        }
    }
}
