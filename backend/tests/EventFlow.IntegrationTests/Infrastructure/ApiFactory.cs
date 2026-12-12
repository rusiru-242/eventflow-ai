using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the API in the "Testing" environment, so user-secrets (loaded only in Development) can never point a
/// test at a real database or a real signing key. Every connection string is set explicitly: empty, or a local
/// Testcontainers database. The JWT and QR signing keys are generated in memory for each factory.
/// </summary>
public abstract class ApiFactoryBase(string defaultConnection) : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";
    public const string Issuer = "eventflow-tests";
    public const string Audience = "eventflow-tests-clients";

    /// <summary>Random per factory; never leaves the test process.</summary>
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    /// <summary>The ticket QR signing key: random per factory, like <see cref="SigningKey"/>.</summary>
    public string QrSigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    /// <summary>Extra settings (applied last, so they win).</summary>
    public Dictionary<string, string?> Settings { get; } = new(StringComparer.Ordinal);

    /// <summary>Extra service registrations (applied after the API's own).</summary>
    public Action<IServiceCollection>? ConfigureServices { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("ConnectionStrings:DefaultConnection", defaultConnection);
        builder.UseSetting("ConnectionStrings:MigrationsConnection", string.Empty);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Qr:SigningKey", QrSigningKey);

        // Generous limits by default (the concurrency tests send thousands of requests a minute from one client);
        // the rate-limiting tests set the real auth limits.
        builder.UseSetting("RateLimiting:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Auth:LoginPerMinute", "10000");
        builder.UseSetting("RateLimiting:Auth:RegisterPerMinute", "10000");
        builder.UseSetting("RateLimiting:Auth:ForgotPasswordPerMinute", "10000");
        builder.UseSetting("RateLimiting:Auth:RefreshPerMinute", "10000");

        // Background jobs never run on their own in tests; a test enables one through Settings or runs it directly.
        foreach (var job in EventFlow.Infrastructure.Jobs.JobsDependencyInjection.JobNames)
        {
            builder.UseSetting($"Jobs:{job}:Enabled", "false");
        }

        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        if (ConfigureServices is { } configure)
        {
            builder.ConfigureTestServices(configure);
        }
    }
}

/// <summary>The API with no database configured.</summary>
public sealed class ApiFactory() : ApiFactoryBase(string.Empty);

/// <summary>The API connected to a local Testcontainers database.</summary>
public sealed class DatabaseApiFactory(string connectionString) : ApiFactoryBase(connectionString);
