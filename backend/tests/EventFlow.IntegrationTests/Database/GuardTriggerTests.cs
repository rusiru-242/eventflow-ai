using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static EventFlow.IntegrationTests.Infrastructure.TestData;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 6: audit_logs and the Q12 tables reject UPDATE, DELETE and TRUNCATE (EF003), even for the owner.</summary>
public class AppendOnlyTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    public static TheoryData<string> Tables => [.. RawSqlObjectsTests.AppendOnlyTables];

    /// <summary>The demo seed fills most tables; the rest get one row here.</summary>
    private static readonly Dictionary<string, string> Inserts = new(StringComparer.Ordinal)
    {
        ["audit_logs"] =
            "INSERT INTO audit_logs (id, occurred_at, actor_type, action, entity_type, entity_id) " +
            "VALUES (gen_random_uuid(), now(), 'System', 'test', 'Test', '1')",
        ["ai_tool_calls"] =
            "INSERT INTO ai_tool_calls (id, workflow_id, agent, tool_name, called_at) " +
            "SELECT gen_random_uuid(), id, 'test-agent', 'test_tool', now() FROM ai_workflows LIMIT 1",
        ["ai_validation_results"] =
            "INSERT INTO ai_validation_results (id, proposal_id, rule_code, severity, passed, message) " +
            "SELECT gen_random_uuid(), id, 'TEST', 'Info', true, 'test' FROM ai_proposals LIMIT 1",
        ["resource_movements"] =
            "INSERT INTO resource_movements (id, allocation_id, type, quantity, occurred_at, performed_by) " +
            "SELECT gen_random_uuid(), a.id, 'CheckOut', 1, now(), a.confirmed_by FROM resource_allocations a " +
            "WHERE a.status = 'Confirmed' LIMIT 1",
    };

    private async Task EnsureRowAsync(string table)
    {
        if (await fixture.ScalarAsync<long>($"SELECT count(*) FROM {table}") == 0)
        {
            await fixture.ExecuteAsync(Inserts[table]);
        }

        (await fixture.ScalarAsync<long>($"SELECT count(*) FROM {table}")).Should().BePositive();
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task Update_delete_and_truncate_are_rejected_with_EF003(string table)
    {
        await EnsureRowAsync(table);
        var oneRow = $"id = (SELECT id FROM {table} LIMIT 1)";

        await ShouldFailWithAsync(() => fixture.ExecuteAsync($"UPDATE {table} SET updated_at = updated_at WHERE {oneRow}"), "EF003");
        await ShouldFailWithAsync(() => fixture.ExecuteAsync($"DELETE FROM {table} WHERE {oneRow}"), "EF003");
        await ShouldFailWithAsync(() => fixture.ExecuteAsync($"TRUNCATE {table} CASCADE"), "EF003");
    }

    [Fact]
    public async Task Changing_history_through_EF_is_classified_as_append_only_violation()
    {
        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                var row = await db.EventStatusHistory.FirstAsync();
                row.Reason = "rewritten";
                await db.SaveChangesAsync();
            }),
            "EF003");

        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure)
            .Should().Be(DatabaseErrorKind.AppendOnlyViolation);
    }
}

/// <summary>Group 7: an AI proposal's content is immutable; only status and execution fields may change (EF004).</summary>
public class ProposalImmutabilityTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    private const string ValidatedProposal = "(SELECT id FROM ai_proposals WHERE status = 'Validated' LIMIT 1)";

    [Fact]
    public async Task Status_may_change()
    {
        const string proposal =
            "event_id = (SELECT id FROM events WHERE slug = 'demo-proposal-ready-design-workshop')";

        (await fixture.ExecuteAsync($"UPDATE ai_proposals SET status = 'UnderReview' WHERE {proposal}")).Should().Be(1);
        (await fixture.ExecuteAsync($"UPDATE ai_proposals SET status = 'Validated' WHERE {proposal}")).Should().Be(1);
    }

    [Theory]
    [InlineData("payload = '{\"source\":\"edited\"}'")]
    [InlineData("version = 2")]
    [InlineData("schema_version = '9.9'")]
    [InlineData("event_id = (SELECT e.id FROM events e WHERE e.id <> ai_proposals.event_id LIMIT 1)")]
    public async Task Content_changes_are_rejected_with_EF004(string assignment)
    {
        await ShouldFailWithAsync(
            () => fixture.ExecuteAsync($"UPDATE ai_proposals SET {assignment} WHERE id = (SELECT id FROM ai_proposals LIMIT 1)"),
            "EF004");
    }

    [Fact]
    public async Task Delete_is_rejected_with_EF004()
    {
        await ShouldFailWithAsync(() => fixture.ExecuteAsync($"DELETE FROM ai_proposals WHERE id = {ValidatedProposal}"), "EF004");
    }

    [Fact]
    public async Task Payload_change_through_EF_is_classified_as_immutable_proposal_violation()
    {
        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                var proposal = await db.AiProposals.FirstAsync(p => p.Status == AiProposalStatus.Validated);
                proposal.Payload = """{"source":"edited"}""";
                await db.SaveChangesAsync();
            }),
            "EF004");

        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure)
            .Should().Be(DatabaseErrorKind.ImmutableProposalViolation);
    }
}
