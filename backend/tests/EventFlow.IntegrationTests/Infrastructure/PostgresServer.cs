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
/// One local postgres:17 container per test run (Testcontainers). On first use it creates a NON-superuser owner role
/// that mimics Neon's neondb_owner (LOGIN CREATEDB CREATEROLE), a template database owned by it, and then, as that
/// owner, applies every EF migration and runs the real scripts/sql/create-app-role.sql and grant-app-privileges.sql
/// with psql. The container's superuser is used only to create the owner role and the template database.
/// Each test class then gets its own fresh copy (<c>CREATE DATABASE … TEMPLATE …</c>); nothing is ever truncated.
/// Only local throwaway credentials are used; no test can reach a real database.
/// </summary>
public static class PostgresServer
{
    public const string TemplateDatabase = "eventflow_template";
    public const string AppRole = "eventflow_app";

    /// <summary>Mimics Neon's neondb_owner: owns the databases, but is not a superuser.</summary>
    public const string OwnerRole = "eventflow_owner";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static PostgreSqlContainer? _container;

    /// <summary>Random per run; only valid for the local test container.</summary>
    public static string AppRolePassword { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>Random per run; only valid for the local test container.</summary>
    private static string OwnerPassword { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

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

    /// <summary>The non-superuser owner role (as neondb_owner on Neon).</summary>
    public static string OwnerConnectionString(string database) => new NpgsqlConnectionStringBuilder(_container!.GetConnectionString())
    {
        Database = database,
        Username = OwnerRole,
        Password = OwnerPassword,
        IncludeErrorDetail = true,
    }.ConnectionString;

    /// <summary>The container's superuser: only for creating the owner role and the template database.</summary>
    private static string SuperuserConnectionString(string database) => new NpgsqlConnectionStringBuilder(_container!.GetConnectionString())
    {
        Database = database,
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

    /// <summary>
    /// Runs a file from scripts/sql with the real psql client in the container, as the owner role, with the app
    /// role's password in EVENTFLOW_APP_DB_PASSWORD (as scripts/db/*.ps1 do). Throws if psql fails.
    /// </summary>
    public static async Task RunSqlScriptAsPsqlOwnerAsync(string database, string scriptName)
    {
        var path = "/tmp/sql/" + scriptName;
        await _container!.CopyAsync(await File.ReadAllBytesAsync(RepoPaths.File("scripts", "sql", scriptName)), path);

        // Hex passwords only (no shell metacharacters); local throwaway credentials.
        var result = await _container.ExecAsync(
        [
            "sh", "-c",
            $"EVENTFLOW_APP_DB_PASSWORD={AppRolePassword} PGPASSWORD={OwnerPassword} " +
            $"psql -X -q -v ON_ERROR_STOP=1 -h localhost -U {OwnerRole} -d {database} -f {path}",
        ]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"psql {scriptName} failed ({result.ExitCode}): {result.Stderr}");
        }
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

        var superuser = SuperuserConnectionString("postgres");
        await ExecuteAsync(superuser, $"CREATE ROLE {OwnerRole} LOGIN CREATEDB CREATEROLE NOSUPERUSER PASSWORD '{OwnerPassword}'");
        await ExecuteAsync(superuser, $"CREATE DATABASE {TemplateDatabase} OWNER {OwnerRole}");

        var template = OwnerConnectionString(TemplateDatabase);
        await using (var services = BuildServices(template))
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EventFlowDbContext>().Database.MigrateAsync();
        }

        await RunSqlScriptAsPsqlOwnerAsync(TemplateDatabase, "create-app-role.sql");
        await RunSqlScriptAsPsqlOwnerAsync(TemplateDatabase, "grant-app-privileges.sql");

        // CREATE DATABASE … TEMPLATE needs the template to have no open sessions.
        NpgsqlConnection.ClearAllPools();
    }
}
