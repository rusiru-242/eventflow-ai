using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace EventFlow.Infrastructure.Persistence;

/// <summary>
/// Used only by the <c>dotnet ef</c> tools. Reads <c>ConnectionStrings:MigrationsConnection</c> (owner role,
/// direct Neon endpoint) from the environment (<c>ConnectionStrings__MigrationsConnection</c>) or the API's
/// user-secrets. Pass <c>-- --offline</c> for commands that never connect (migrations add / script).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<EventFlowDbContext>
{
    /// <summary>Same id as EventFlow.Api's &lt;UserSecretsId&gt;. Not a secret; it only names the local secrets file.</summary>
    public const string ApiUserSecretsId = "18dac172-d5ce-4b79-b323-f185b2a68002";

    public const string OfflineArgument = "--offline";

    public EventFlowDbContext CreateDbContext(string[] args)
    {
        string connectionString;
        if (args.Contains(OfflineArgument, StringComparer.OrdinalIgnoreCase))
        {
            // Placeholder that is never opened: lets "migrations add/script" run without credentials.
            connectionString = "Host=offline.invalid;Database=eventflow";
        }
        else
        {
            var configuration = new ConfigurationBuilder()
                .AddUserSecrets(ApiUserSecretsId, reloadOnChange: false)
                .AddEnvironmentVariables()
                .Build();

            connectionString = configuration.GetConnectionString("MigrationsConnection") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:MigrationsConnection is not configured. Set it with " +
                    "'dotnet user-secrets set \"ConnectionStrings:MigrationsConnection\" \"<owner, direct endpoint>\" --project src/EventFlow.Api' " +
                    "or the environment variable ConnectionStrings__MigrationsConnection. See docs/NEON_SETUP.md. " +
                    "For commands that do not connect, append: -- --offline");
            }
        }

        var options = new DbContextOptionsBuilder<EventFlowDbContext>();
        PersistenceSetup.ConfigureNpgsql(options, connectionString, new PersistenceOptions());
        return new EventFlowDbContext(options.Options);
    }
}
