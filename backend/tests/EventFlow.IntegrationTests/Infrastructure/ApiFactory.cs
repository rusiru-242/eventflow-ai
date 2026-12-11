using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the API in the "Testing" environment, so user-secrets (loaded only in Development) can never point a
/// test at a real database. Every connection string is set explicitly: empty, or a local Testcontainers database.
/// </summary>
public abstract class ApiFactoryBase(string defaultConnection) : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("ConnectionStrings:DefaultConnection", defaultConnection);
        builder.UseSetting("ConnectionStrings:MigrationsConnection", string.Empty);
    }
}

/// <summary>The API with no database configured.</summary>
public sealed class ApiFactory() : ApiFactoryBase(string.Empty);

/// <summary>The API connected to a local Testcontainers database.</summary>
public sealed class DatabaseApiFactory(string connectionString) : ApiFactoryBase(connectionString);
