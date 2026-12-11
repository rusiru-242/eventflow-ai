using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Persistence.Seeding;

namespace EventFlow.Api.Seeding;

/// <summary>
/// <c>dotnet run --project src/EventFlow.Api -- seed [--demo] [--connection-name NAME]</c>
/// Seeds the database and exits without starting the web host. Uses <c>ConnectionStrings:MigrationsConnection</c>
/// (the owner role) unless <c>--connection-name</c> says otherwise. Connection strings are never printed.
/// </summary>
internal static class SeedCommand
{
    public const string Verb = "seed";

    private const string Usage =
        "Usage: dotnet run --project src/EventFlow.Api -- seed [--demo] [--connection-name <name>]\n" +
        "  --demo                    also seed demo data (Development only; needs Seed:DemoUserPassword)\n" +
        "  --connection-name <name>  connection string name (default: MigrationsConnection)";

    public static bool IsInvoked(string[] args) => args.Length > 0 && string.Equals(args[0], Verb, StringComparison.Ordinal);

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryParse(args.AsSpan(1), out var demo, out var connectionName))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environments.Production;

        // Command-line arguments are deliberately not passed on: configuration comes from appsettings,
        // user-secrets and environment variables only.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = [],
            EnvironmentName = environmentName,
            ApplicationName = typeof(SeedCommand).Assembly.GetName().Name,
        });

        // Like the EF design-time factory, read user-secrets in every environment, then let environment variables win.
        builder.Configuration.AddUserSecrets(typeof(SeedCommand).Assembly, optional: true);
        builder.Configuration.AddEnvironmentVariables();
        // Seed rows are reference/demo data, not user actions: no generic audit rows for them.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Persistence:AuditEnabled"] = "false" });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

        builder.Services.AddInfrastructure(builder.Configuration, connectionName);

        using var host = builder.Build();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SeedCommand).FullName!);

        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(connectionName)))
        {
            logger.LogError(
                "ConnectionStrings:{ConnectionName} is not configured. Set it with user-secrets or the environment variable ConnectionStrings__{ConnectionName} (see docs/NEON_SETUP.md).",
                connectionName, connectionName);
            return 1;
        }

        demo |= builder.Configuration.GetValue<bool>("Seed:Demo");
        var request = new SeedRequest(demo, environmentName, demo ? builder.Configuration["Seed:DemoUserPassword"] : null);

        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();

            logger.LogInformation(
                "Seeding {Scope} data using connection {ConnectionName} in environment {Environment}",
                demo ? "reference and demo" : "reference", connectionName, environmentName);

            var result = await seeder.SeedAsync(request);

            logger.LogInformation(
                "Seeding finished: {ReferenceRows} reference rows and {DemoRows} demo rows added",
                result.ReferenceRowsAdded, result.DemoRowsAdded);
            return 0;
        }
#pragma warning disable CA1031 // Command-line entry point: report and exit non-zero.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // Only the type and message: Npgsql messages never include the password, and no connection string is logged.
            logger.LogError("Seeding failed: {ExceptionType}: {Message}", ex.GetType().Name, ex.Message);
            return 1;
        }
    }

    private static bool TryParse(ReadOnlySpan<string> args, out bool demo, out string connectionName)
    {
        demo = false;
        connectionName = DependencyInjection.MigrationsConnectionName;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--demo":
                    demo = true;
                    break;
                case "--connection-name" when i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]):
                    connectionName = args[++i];
                    break;
                default:
                    return false;
            }
        }

        return true;
    }
}
