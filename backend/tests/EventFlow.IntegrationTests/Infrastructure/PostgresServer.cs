using System.Security.Cryptography;
using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>
/// One local postgres:17 container per test run (Testcontainers). On first use it creates a template database,
/// applies every EF migration and the real grants script to it, and creates the eventflow_app role.
/// Each test class then gets its own fresh copy (<c>CREATE DATABASE … TEMPLATE …</c>); nothing is ever truncated.
/// Only local throwaway credentials are used; no test can reach a real database.
/// </summary>
public static class PostgresServer
{
    public const string TemplateDatabase = "eventflow_template";
    public const string AppRole = "eventflow_app";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static PostgreSqlContainer? _container;

    /// <summary>Random per run; only valid for the local test container.</summary>
    public static string AppRolePassword { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>Creates a fresh database: a copy of the migrated template, or empty.</summary>
    public static async Task<string> CreateDatabaseAsync(bool fromTemplate = true)
    {
        await Gate.WaitAsync();
        try
        {
            await EnsureStartedAsync();
            var name = "t_" + Guid.NewGuid().ToString("N");
            await ExecuteAsync(
                OwnerConnectionString("postgres"),
                fromTemplate ? $"CREATE DATABASE \"{name}\" TEMPLATE {TemplateDatabase}" : $"CREATE DATABASE \"{name}\"");
            return name;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static string OwnerConnectionString(string database) => new NpgsqlConnectionStringBuilder(_container!.GetConnectionString())
    {
        Database = database,
        IncludeErrorDetail = true,
    }.ConnectionString;

    public static string AppConnectionString(string database) => new NpgsqlConnectionStringBuilder(_container!.GetConnectionString())
    {
        Database = database,
        Username = AppRole,
        Password = AppRolePassword,
    }.ConnectionString;

    /// <summary>Builds the Infrastructure services (as the API does) for a connection string.</summary>
    public static ServiceProvider BuildServices(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:" + DependencyInjection.DefaultConnectionName] = connectionString,
            })
            .Build();

        return new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
    }

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>The grants script without its psql header lines (lines starting with a backslash).</summary>
    public static string GrantScriptSql() => string.Join(
        '\n',
        File.ReadAllLines(RepoPaths.File("scripts", "sql", "grant-app-privileges.sql"))
            .Where(line => !line.TrimStart().StartsWith('\\')));

    private static async Task EnsureStartedAsync()
    {
        if (_container is not null)
        {
            return;
        }

        var container = new PostgreSqlBuilder("postgres:17")
            .WithCommand("-c", "max_connections=400")
            .Build();
        await container.StartAsync();
        _container = container;

        await ExecuteAsync(OwnerConnectionString("postgres"), $"CREATE DATABASE {TemplateDatabase}");

        var template = OwnerConnectionString(TemplateDatabase);
        await using (var services = BuildServices(template))
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EventFlowDbContext>().Database.MigrateAsync();
        }

        await ExecuteAsync(template, $"CREATE ROLE {AppRole} LOGIN PASSWORD '{AppRolePassword}'");
        await ExecuteAsync(template, GrantScriptSql());

        // CREATE DATABASE … TEMPLATE needs the template to have no open sessions.
        NpgsqlConnection.ClearAllPools();
    }
}
