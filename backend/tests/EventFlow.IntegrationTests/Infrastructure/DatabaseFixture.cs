using System.Security.Cryptography;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>A fresh database (copy of the migrated template) for one test class.</summary>
public class DatabaseFixture : IAsyncLifetime
{
    public string DatabaseName { get; private set; } = string.Empty;

    /// <summary>Owner connection string: the non-superuser owner role (as neondb_owner on Neon).</summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>The runtime role eventflow_app, with the privileges from scripts/sql/grant-app-privileges.sql.</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    public ServiceProvider Services { get; private set; } = null!;

    /// <summary>Raw Npgsql connections as the owner (used for explicit transactions and concurrency tests).</summary>
    public NpgsqlDataSource Owner { get; private set; } = null!;

    public NpgsqlDataSource App { get; private set; } = null!;

    protected virtual bool FromTemplate => true;

    public virtual async Task InitializeAsync()
    {
        DatabaseName = await PostgresServer.CreateDatabaseAsync(FromTemplate);
        ConnectionString = PostgresServer.OwnerConnectionString(DatabaseName);
        AppConnectionString = PostgresServer.AppConnectionString(DatabaseName);
        Services = PostgresServer.BuildServices(ConnectionString);
        Owner = NpgsqlDataSource.Create(ConnectionString);
        App = NpgsqlDataSource.Create(AppConnectionString);
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        await Owner.DisposeAsync();
        await App.DisposeAsync();
    }

    /// <summary>Runs work in a new DI scope with its own DbContext (interceptors included).</summary>
    public async Task<T> WithDbAsync<T>(Func<EventFlowDbContext, Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<EventFlowDbContext>());
    }

    public Task WithDbAsync(Func<EventFlowDbContext, Task> work) => WithDbAsync(async db =>
    {
        await work(db);
        return true;
    });

    public async Task<T?> ScalarAsync<T>(string sql)
    {
        await using var command = Owner.CreateCommand(sql);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)value;
    }

    public async Task<int> ExecuteAsync(string sql)
    {
        await using var command = Owner.CreateCommand(sql);
        return await command.ExecuteNonQueryAsync();
    }
}

/// <summary>A fresh database with reference and demo data (seeded as in Development).</summary>
public sealed class SeededDatabaseFixture : DatabaseFixture
{
    /// <summary>Random per fixture (local throwaway database); meets the password policy.</summary>
    public string DemoPassword { get; } = "Dp1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(new SeedRequest(
            IncludeDemo: true,
            EnvironmentName: "Development",
            DemoUserPassword: DemoPassword));
    }
}

/// <summary>An empty database with no migrations applied.</summary>
public sealed class EmptyDatabaseFixture : DatabaseFixture
{
    protected override bool FromTemplate => false;
}
