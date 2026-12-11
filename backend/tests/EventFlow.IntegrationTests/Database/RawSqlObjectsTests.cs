using EventFlow.Domain.Common;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 2: every object from migration 2 (ExtensionsExclusionsTriggers) exists.</summary>
public class RawSqlObjectsTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>audit_logs plus the Q12 tables (docs/DATABASE_DESIGN.md §4.3).</summary>
    public static readonly string[] AppendOnlyTables =
    [
        "audit_logs", "approval_decisions", "event_status_history", "check_ins", "resource_movements",
        "ai_tool_calls", "ai_validation_results", "ai_proposal_items",
    ];

    private async Task<List<string>> NamesAsync(string sql)
    {
        var names = new List<string>();
        await using var command = fixture.Owner.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    [Fact]
    public async Task Btree_gist_extension_is_installed()
    {
        (await NamesAsync("SELECT extname FROM pg_extension")).Should().Contain("btree_gist");
    }

    [Fact]
    public async Task Exclusion_constraints_exist()
    {
        (await NamesAsync("SELECT conname FROM pg_constraint WHERE contype = 'x'"))
            .Should().BeEquivalentTo("ex_venue_reservations_no_overlap", "ex_venue_blocks_no_overlap");
    }

    [Fact]
    public async Task Allocation_gist_index_exists()
    {
        (await NamesAsync("SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_resource_allocations_equipment_id_during'"))
            .Should().ContainSingle().Which.Should().Contain("USING gist (equipment_id, during)");
    }

    [Fact]
    public async Task Trigger_functions_exist()
    {
        (await NamesAsync("SELECT proname FROM pg_proc WHERE proname LIKE 'fn\\_%'"))
            .Should().BeEquivalentTo("fn_venue_block_reservation_guard", "fn_reject_modification", "fn_ai_proposals_immutable");
    }

    [Fact]
    public async Task Exactly_the_designed_triggers_exist()
    {
        var expected = AppendOnlyTables
            .SelectMany(t => new[] { $"tg_{t}_append_only", $"tg_{t}_no_truncate" })
            .Concat(["tg_venue_reservations_block_overlap", "tg_venue_blocks_reservation_overlap", "tg_ai_proposals_immutable"]);

        (await NamesAsync("SELECT tgname FROM pg_trigger WHERE NOT tgisinternal")).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task Every_append_only_entity_has_a_guarded_table()
    {
        var tables = await fixture.WithDbAsync(db => Task.FromResult(db.Model.GetEntityTypes()
            .Where(t => typeof(IAppendOnly).IsAssignableFrom(t.ClrType))
            .Select(t => t.GetTableName()!)
            .ToList()));

        tables.Should().NotBeEmpty().And.BeSubsetOf(AppendOnlyTables);
    }
}
