using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 1: migrations go up, are a no-op when re-run, go fully down, and come back up.</summary>
public class MigrationTests(EmptyDatabaseFixture fixture) : IClassFixture<EmptyDatabaseFixture>
{
    private const string ReminderIndex = "SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_outbox_messages_approval_reminder'";

    private const string CountTables =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'";

    [Fact]
    public async Task Migrations_go_up_are_idempotent_go_down_and_up_again()
    {
        await fixture.WithDbAsync(async db =>
        {
            // Up
            await db.Database.MigrateAsync();
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(db.Database.GetMigrations());
            (await fixture.ScalarAsync<long>(CountTables)).Should().Be(54, "53 tables plus __EFMigrationsHistory");

            // No-op
            await db.Database.MigrateAsync();
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(10);
            (await fixture.ScalarAsync<long>(ReminderIndex)).Should().Be(1, "migration 4 adds the approval reminder index in raw SQL");

            // Down to migration 1 (reverts 4, 3, then 2): the raw-SQL objects go, the tables stay; then up again.
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(db.Database.GetMigrations().First());
            (await fixture.ScalarAsync<long>(CountTables)).Should().Be(53);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal")).Should().Be(0);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_constraint WHERE contype = 'x'")).Should().Be(0);
            (await fixture.ScalarAsync<long>(ReminderIndex)).Should().Be(0, "migration 4's Down drops it");
            await db.Database.MigrateAsync();
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal")).Should().Be(19);
            (await fixture.ScalarAsync<long>(ReminderIndex)).Should().Be(1);

            // Down to nothing: only the (empty) history table remains, and every raw-SQL object is gone.
            await migrator.MigrateAsync(Migration.InitialDatabase);
            (await fixture.ScalarAsync<long>(CountTables)).Should().Be(1);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(0);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_proc WHERE proname LIKE 'fn\\_%'")).Should().Be(0);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_extension WHERE extname = 'btree_gist'")).Should().Be(0);

            // Up again
            await db.Database.MigrateAsync();
            (await fixture.ScalarAsync<long>(CountTables)).Should().Be(54);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal")).Should().Be(19);
        });
    }

    [Fact]
    public void Model_has_no_changes_missing_from_the_migrations()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([DesignTimeDbContextFactory.OfflineArgument]);

        db.Database.HasPendingModelChanges().Should().BeFalse("run 'dotnet ef migrations add' after changing the model");
    }
}

/// <summary>Group 1: the committed idempotent script (docs/db/migrations.sql) is current and can be applied twice.</summary>
public class MigrationScriptTests(EmptyDatabaseFixture fixture) : IClassFixture<EmptyDatabaseFixture>
{
    private static string Normalize(string sql) => sql.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('﻿', ' ', '\n');

    [Fact]
    public void Committed_script_matches_the_migrations()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([DesignTimeDbContextFactory.OfflineArgument]);
        var generated = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);

        var committed = File.ReadAllText(RepoPaths.File("docs", "db", "migrations.sql"));

        Normalize(committed).Should().Be(Normalize(generated), "regenerate docs/db/migrations.sql (see docs/NEON_SETUP.md)");
    }

    [Fact]
    public async Task Committed_script_applies_twice_to_an_empty_database()
    {
        var script = File.ReadAllText(RepoPaths.File("docs", "db", "migrations.sql"));

        await fixture.ExecuteAsync(script);
        await fixture.ExecuteAsync(script);

        (await fixture.ScalarAsync<long>("SELECT count(*) FROM \"__EFMigrationsHistory\"")).Should().Be(10);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal")).Should().Be(19);
    }
}
