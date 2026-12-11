using EventFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.Infrastructure.Persistence;

internal static class PersistenceSetup
{
    public const string MigrationsHistoryTable = "__EFMigrationsHistory";

    public static void ConfigureNpgsql(DbContextOptionsBuilder builder, string connectionString, PersistenceOptions options) =>
        Configure(builder, npgsql => builder.UseNpgsql(connectionString, npgsql), options);

    public static void ConfigureNpgsql(DbContextOptionsBuilder builder, NpgsqlDataSource dataSource, PersistenceOptions options) =>
        Configure(builder, npgsql => builder.UseNpgsql(dataSource, npgsql), options);

    private static void Configure(
        DbContextOptionsBuilder builder,
        Action<Action<Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder>> useNpgsql,
        PersistenceOptions options)
    {
        useNpgsql(npgsql => npgsql
            .MigrationsAssembly(typeof(MigrationsMarker).Assembly.GetName().Name)
            .MigrationsHistoryTable(MigrationsHistoryTable)
            .CommandTimeout(options.CommandTimeoutSeconds)
            .EnableRetryOnFailure(options.MaxRetryCount, TimeSpan.FromSeconds(options.MaxRetryDelaySeconds), errorCodesToAdd: null));
        builder.UseSnakeCaseNamingConvention();
    }
}
