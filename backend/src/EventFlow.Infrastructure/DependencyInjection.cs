using EventFlow.Application.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Interceptors;
using EventFlow.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EventFlow.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Name of the runtime connection string (eventflow_app role, pooled Neon endpoint).</summary>
    public const string DefaultConnectionName = "DefaultConnection";

    /// <summary>Name of the owner connection string (migrations and seeding, direct Neon endpoint).</summary>
    public const string MigrationsConnectionName = "MigrationsConnection";

    /// <summary>
    /// Registers persistence. When the connection string is missing the API still starts:
    /// the database health check reports Unhealthy and resolving the DbContext throws a clear error.
    /// </summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration configuration, string connectionName = DefaultConnectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PersistenceOptions>().Bind(configuration.GetSection(PersistenceOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<ICurrentUserAccessor, NullCurrentUserAccessor>();
        services.AddSingleton<IDatabaseErrorClassifier, PostgresErrorClassifier>();

        services.AddScoped<TimestampsInterceptor>();
        services.AddScoped<AuthorshipInterceptor>();
        services.AddSingleton<UtcDateTimeInterceptor>();
        services.AddScoped<AuditInterceptor>();
        services.TryAddSingleton<Common.OutboxSignal>();
        services.TryAddSingleton<Common.AiDispatchSignal>();
        services.AddScoped<Common.OutboxKickInterceptor>();
        services.AddScoped<DatabaseSeeder>();

        var connectionString = configuration.GetConnectionString(connectionName);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
        }

        services.AddDbContext<EventFlowDbContext>((sp, options) =>
        {
            var dataSource = sp.GetService<NpgsqlDataSource>() ?? throw new InvalidOperationException(
                $"ConnectionStrings:{connectionName} is not configured. See docs/NEON_SETUP.md.");

            PersistenceSetup.ConfigureNpgsql(options, dataSource, sp.GetRequiredService<IOptions<PersistenceOptions>>().Value);
            // Order matters: timestamps and authorship are filled in first, then every DateTime is checked for UTC,
            // and the audit interceptor sees the final values.
            options.AddInterceptors(
                sp.GetRequiredService<TimestampsInterceptor>(),
                sp.GetRequiredService<AuthorshipInterceptor>(),
                sp.GetRequiredService<UtcDateTimeInterceptor>(),
                sp.GetRequiredService<AuditInterceptor>(),
                sp.GetRequiredService<Common.OutboxKickInterceptor>());
        });

        return services;
    }
}
