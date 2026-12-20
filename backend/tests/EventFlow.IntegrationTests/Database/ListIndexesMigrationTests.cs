using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Npgsql;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Phase 18 list indexes exist after migrating, with the shapes the EXPLAIN review chose.</summary>
public class ListIndexesMigrationTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Theory]
    [InlineData("ix_audit_logs_occurred_at_id", "(occurred_at DESC, id DESC)")]
    [InlineData("ix_events_starts_at_id", "(starts_at DESC, id)")]
    [InlineData("ix_budget_items_live_amount", "INCLUDE (amount)")]
    public async Task The_index_exists_with_its_definition(string name, string fragment)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT indexdef FROM pg_indexes WHERE indexname = @n", connection);
        command.Parameters.AddWithValue("n", name);
        (await command.ExecuteScalarAsync() as string).Should().Contain(fragment);
    }
}
