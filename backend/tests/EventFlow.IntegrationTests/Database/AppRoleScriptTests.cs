using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Npgsql;

namespace EventFlow.IntegrationTests.Database;

/// <summary>
/// scripts/sql/create-app-role.sql must work for a NON-superuser database owner, as on Neon (neondb_owner has
/// CREATEROLE and CREATEDB but not SUPERUSER). The fixture runs every script as such an owner; these tests make
/// sure it stays that way.
/// </summary>
public class AppRoleScriptTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    [Fact]
    public async Task Owner_role_used_for_migrations_and_scripts_is_not_a_superuser()
    {
        await using var command = fixture.Owner.CreateCommand(
            "SELECT current_user::text, rolsuper, rolcreaterole, rolcreatedb, rolreplication, rolbypassrls " +
            "FROM pg_roles WHERE rolname = current_user");
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();

        reader.GetString(0).Should().Be(PostgresServer.OwnerRole);
        reader.GetBoolean(1).Should().BeFalse("Neon's neondb_owner is not a superuser");
        reader.GetBoolean(2).Should().BeTrue();
        reader.GetBoolean(3).Should().BeTrue();
        reader.GetBoolean(4).Should().BeFalse();
        reader.GetBoolean(5).Should().BeFalse();
    }

    [Fact]
    public async Task Owner_role_owns_the_database_and_its_tables()
    {
        (await fixture.ScalarAsync<string>("SELECT pg_get_userbyid(datdba)::text FROM pg_database WHERE datname = current_database()"))
            .Should().Be(PostgresServer.OwnerRole);
        (await fixture.ScalarAsync<long>(
            $"SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner <> '{PostgresServer.OwnerRole}'"))
            .Should().Be(0);
    }

    [Fact]
    public async Task App_role_has_no_elevated_attributes_and_has_its_timeouts()
    {
        await using var command = fixture.Owner.CreateCommand(
            "SELECT rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls, rolcanlogin, " +
            $"coalesce(array_to_string(rolconfig, ','), '') FROM pg_roles WHERE rolname = '{PostgresServer.AppRole}'");
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();

        reader.GetBoolean(0).Should().BeFalse();
        reader.GetBoolean(1).Should().BeTrue();
        reader.GetString(2).Should().Contain("statement_timeout=30s").And.Contain("idle_in_transaction_session_timeout=60s");
    }

    [Fact]
    public async Task Create_app_role_script_can_be_rerun_by_the_non_superuser_owner()
    {
        // Second run = password rotation path (ALTER ROLE ... PASSWORD, ALTER ROLE ... SET, GRANT/REVOKE on schema).
        // The fixture's password is reused, so other test classes are not affected.
        await PostgresServer.RunSqlScriptAsPsqlOwnerAsync(fixture.DatabaseName, "create-app-role.sql");
        await PostgresServer.RunSqlScriptAsPsqlOwnerAsync(fixture.DatabaseName, "grant-app-privileges.sql");

        await using var app = new NpgsqlConnection(fixture.AppConnectionString);
        await app.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT current_user::text", app);
        (await command.ExecuteScalarAsync()).Should().Be(PostgresServer.AppRole);
    }
}
