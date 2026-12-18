using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Migration 7 (<c>RunKind</c>): the backfill from the old step-row convention, the constraints, and the way back.</summary>
public class RunKindMigrationTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    private const string Previous = "20261214075647_AiRunLifecycle";

    private async Task<(Guid EventId, Guid RequestId)> AnEventAsync() =>
        await fixture.WithDbAsync(async db =>
        {
            var request = await db.EventRequests.AsNoTracking().OrderBy(r => r.Id).FirstAsync();
            return (request.EventId, request.Id);
        });

    [Fact]
    public async Task Existing_runs_keep_their_rows_and_venue_runs_are_found_by_their_step_row()
    {
        var (eventId, requestId) = await AnEventAsync();
        Guid venueRun = Guid.Empty, planningRun = Guid.Empty;
        await fixture.WithDbAsync(async db =>
        {
            var before = await db.AiWorkflows.CountAsync();
            before.Should().BeGreaterThan(0, "the demo seed has runs");

            // Go back to the state before migration 7, then write what Phase 15 wrote: a venue run marked by a step row.
            await db.GetService<IMigrator>().MigrateAsync(Previous);
            (await fixture.ScalarAsync<long>(
                "SELECT count(*) FROM information_schema.columns WHERE table_name = 'ai_workflows' AND column_name = 'kind'")).Should().Be(0);

            planningRun = Guid.CreateVersion7();
            venueRun = Guid.CreateVersion7();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ai_workflows (id, event_id, event_request_id, status, created_at, updated_at)
                SELECT {planningRun}, {eventId}, {requestId}, 'Failed', now(), now();
                """);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ai_workflows (id, event_id, event_request_id, status, created_at, updated_at)
                SELECT {venueRun}, {eventId}, {requestId}, 'Failed', now(), now();
                """);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ai_workflow_steps (id, workflow_id, step_key, agent, status, summary, created_at, updated_at)
                SELECT {Guid.CreateVersion7()}, {venueRun}, 'venue_search', 'venue', 'Pending', to_jsonb(1), now(), now();
                """);

            await db.Database.MigrateAsync();

            (await fixture.ScalarAsync<long>("SELECT count(*) FROM ai_workflows")).Should().Be(before + 2, "nothing is lost");
            (await fixture.ScalarAsync<string>($"SELECT kind FROM ai_workflows WHERE id = '{venueRun}'")).Should().Be("venue_search");
            (await fixture.ScalarAsync<string>($"SELECT kind FROM ai_workflows WHERE id = '{planningRun}'")).Should().Be("planning");
            (await fixture.ScalarAsync<long>("SELECT count(*) FROM ai_workflows WHERE kind <> 'planning'")).Should().Be(1);
        });
    }

    [Fact]
    public async Task The_constraints_allow_one_active_run_per_event_and_kind_and_only_known_kinds()
    {
        var (eventId, requestId) = await AnEventAsync();
        await fixture.WithDbAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlAsync($"DELETE FROM ai_workflows WHERE event_id = {eventId} AND status IN ('Queued','Running')");

            async Task Insert(string kind) => await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ai_workflows (id, event_id, event_request_id, status, kind, created_at, updated_at)
                SELECT {Guid.CreateVersion7()}, {eventId}, {requestId}, 'Queued', {kind}, now(), now();
                """);

            await Insert("planning");
            await Insert("venue_search");
            await Insert("resource_search");
            await Insert("budget_check"); // four kinds side by side
            (await FailureAsync(() => Insert("venue_search"))).Should().Contain("ux_ai_workflows_one_active_per_event_kind");
            (await FailureAsync(() => Insert("bogus"))).Should().Contain("ck_ai_workflows_kind");
            await db.Database.ExecuteSqlAsync($"DELETE FROM ai_workflows WHERE event_id = {eventId} AND status = 'Queued'");
        });
    }

    [Fact]
    public async Task Going_back_cancels_extra_active_runs_instead_of_deleting_and_coming_up_again_works()
    {
        var (eventId, requestId) = await AnEventAsync();
        await fixture.WithDbAsync(async db =>
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlAsync($"DELETE FROM ai_workflows WHERE event_id = {eventId} AND status IN ('Queued','Running')");
            var stamp = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var older = Guid.CreateVersion7(stamp);
            var newer = Guid.CreateVersion7(stamp.AddSeconds(1));
            foreach (var (id, kind, at) in new[] { (older, "planning", -2), (newer, "resource_search", -1) })
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO ai_workflows (id, event_id, event_request_id, status, kind, created_at, updated_at)
                    SELECT {id}, {eventId}, {requestId}, 'Queued', {kind}, now() + ({at} * interval '1 minute'), now();
                    """);
            }

            await db.GetService<IMigrator>().MigrateAsync(Previous);
            (await fixture.ScalarAsync<string>($"SELECT status FROM ai_workflows WHERE id = '{older}'")).Should().Be("Cancelled");
            (await fixture.ScalarAsync<string>($"SELECT status FROM ai_workflows WHERE id = '{newer}'")).Should().Be("Queued");
            (await fixture.ScalarAsync<long>($"SELECT count(*) FROM ai_workflows WHERE id IN ('{older}','{newer}')")).Should().Be(2);

            await db.Database.MigrateAsync();
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            await db.Database.ExecuteSqlAsync($"DELETE FROM ai_workflows WHERE id = {newer}");
        });
    }

    private static async Task<string> FailureAsync(Func<Task> action)
    {
        try
        {
            await action();
            return "";
        }
        catch (Exception ex)
        {
            return ex.ToString();
        }
    }
}
