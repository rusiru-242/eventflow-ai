using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using static EventFlow.IntegrationTests.Infrastructure.TestData;

namespace EventFlow.IntegrationTests.Database;

/// <summary>
/// Group 10: the runtime role eventflow_app, with exactly the privileges from scripts/sql/grant-app-privileges.sql
/// (applied to the template database), connected as itself.
/// </summary>
public class GrantsTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    /// <summary>Decision Q4: tables the app may never delete from.</summary>
    private static readonly string[] NeverDelete =
    [
        "event_budgets", "budget_items", "expenses", "venue_reservations", "resource_allocations", "resource_movements",
        "approval_requests", "approval_decisions", "ai_workflows", "ai_workflow_steps", "ai_proposals", "ai_proposal_items",
        "ai_validation_results", "ai_tool_calls", "event_status_history", "check_ins", "tickets", "event_registrations",
    ];

    private Task<bool> HasPrivilegeAsync(string table, string privilege) => fixture.ScalarAsync<bool>(
        $"SELECT has_table_privilege('{PostgresServer.AppRole}', 'public.\"{table}\"', '{privilege}')");

    private async Task<List<string>> TablesAsync()
    {
        var tables = new List<string>();
        await using var command = fixture.Owner.CreateCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    [Fact]
    public async Task App_role_has_the_designed_privileges_on_every_table()
    {
        var tables = await TablesAsync();
        tables.Should().HaveCount(53);

        foreach (var table in tables)
        {
            (await HasPrivilegeAsync(table, "SELECT")).Should().BeTrue(table);
            (await HasPrivilegeAsync(table, "TRUNCATE")).Should().BeFalse(table);

            var isHistory = table == "__EFMigrationsHistory";
            (await HasPrivilegeAsync(table, "INSERT")).Should().Be(!isHistory, table);
            (await HasPrivilegeAsync(table, "UPDATE")).Should().Be(!isHistory && table != "audit_logs", table);
            (await HasPrivilegeAsync(table, "DELETE")).Should().Be(
                !isHistory && table != "audit_logs" && !NeverDelete.Contains(table), table);
        }
    }

    [Fact]
    public async Task App_role_can_read_and_write_data()
    {
        await using var app = await fixture.App.OpenConnectionAsync();
        await using var tx = await app.BeginTransactionAsync();

        (await ExecuteAsync(app, "UPDATE venues SET name = name WHERE slug LIKE 'demo-%'", tx)).Should().Be(6);
        (await ExecuteAsync(app, "DELETE FROM venue_feature_links WHERE venue_id IN (SELECT id FROM venues LIMIT 1)", tx))
            .Should().BePositive();

        // Identity's integer identity column needs the sequence privilege.
        (await ExecuteAsync(app,
            "INSERT INTO user_claims (user_id, claim_type, claim_value) SELECT id, 'test', 'v' FROM users LIMIT 1", tx))
            .Should().Be(1);
        (await ExecuteAsync(app, "SELECT 1 FROM \"__EFMigrationsHistory\"", tx)).Should().Be(-1);

        await tx.RollbackAsync();
    }

    [Theory]
    [InlineData("UPDATE audit_logs SET action = action")]
    [InlineData("DELETE FROM audit_logs")]
    [InlineData("DELETE FROM event_budgets")]
    [InlineData("DELETE FROM tickets")]
    [InlineData("TRUNCATE venues")]
    [InlineData("CREATE TABLE app_must_not_create (id int)")]
    [InlineData("DROP TABLE venues")]
    [InlineData("ALTER TABLE venues ADD COLUMN x int")]
    [InlineData("INSERT INTO \"__EFMigrationsHistory\" VALUES ('x', 'y')")]
    public async Task App_role_is_denied(string sql)
    {
        await using var app = await fixture.App.OpenConnectionAsync();

        var failure = await ShouldFailWithAsync(() => ExecuteAsync(app, sql), "42501");
        failure.MessageText.Should().ContainAny("must be owner", "permission denied");
    }

    [Fact]
    public async Task Append_only_trigger_also_stops_the_app_role_where_it_may_update()
    {
        await using var app = await fixture.App.OpenConnectionAsync();

        await ShouldFailWithAsync(() => ExecuteAsync(app, "UPDATE approval_decisions SET comment = comment"), "EF003");
    }

    [Fact]
    public async Task Grants_script_is_idempotent()
    {
        await fixture.ExecuteAsync(PostgresServer.GrantScriptSql());
        await fixture.ExecuteAsync(PostgresServer.GrantScriptSql());

        (await HasPrivilegeAsync("venues", "DELETE")).Should().BeTrue();
        (await HasPrivilegeAsync("event_budgets", "DELETE")).Should().BeFalse();
        (await HasPrivilegeAsync("audit_logs", "UPDATE")).Should().BeFalse();
    }
}
