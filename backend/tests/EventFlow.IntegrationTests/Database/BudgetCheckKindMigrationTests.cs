using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Migration 8 (<c>BudgetCheckKind</c>): only the kind CHECK changes; the way back keeps every run.</summary>
public class BudgetCheckKindMigrationTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    private const string Previous = "20261218101145_RunKind";

    [Fact]
    public async Task Budget_runs_are_accepted_only_after_the_migration_and_going_back_keeps_them_as_history()
    {
        var (eventId, requestId) = await fixture.WithDbAsync(async db =>
        {
            var request = await db.EventRequests.AsNoTracking().OrderBy(r => r.Id).FirstAsync();
            return (request.EventId, request.Id);
        });
        await fixture.WithDbAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlAsync($"DELETE FROM ai_workflows WHERE event_id = {eventId} AND status IN ('Queued','Running')");
            var before = await db.AiWorkflows.CountAsync();
            var active = Guid.CreateVersion7();
            var done = Guid.CreateVersion7();
            foreach (var (id, status) in new[] { (active, "Queued"), (done, "Failed") })
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO ai_workflows (id, event_id, event_request_id, status, kind, created_at, updated_at)
                    SELECT {id}, {eventId}, {requestId}, {status}, 'budget_check', now(), now();
                    """);
            }

            await db.GetService<IMigrator>().MigrateAsync(Previous);
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM ai_workflows")).Should().Be(before + 2, "no run is deleted");
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM ai_workflows WHERE kind = 'budget_check'")).Should().Be(0);
            (await fixture.ScalarAsync<string>($"SELECT status FROM ai_workflows WHERE id = '{active}'")).Should().Be("Cancelled");
            (await fixture.ScalarAsync<string>($"SELECT status FROM ai_workflows WHERE id = '{done}'")).Should().Be("Failed");

            // The old rule refuses the new kind again.
            var refused = false;
            try
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO ai_workflows (id, event_id, event_request_id, status, kind, created_at, updated_at)
                    SELECT {Guid.CreateVersion7()}, {eventId}, {requestId}, 'Failed', 'budget_check', now(), now();
                    """);
            }
            catch (Exception ex)
            {
                refused = ex.ToString().Contains("ck_ai_workflows_kind", StringComparison.Ordinal);
            }

            refused.Should().BeTrue();
            await db.Database.MigrateAsync();
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        });
    }
}
