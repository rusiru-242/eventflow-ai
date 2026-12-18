using System.Security.Cryptography;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Persistence.Seeding;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 11: seeding is idempotent and matches the reference design; demo data is Development-only.</summary>
public class SeedingTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private static readonly string Password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private async Task<SeedResult> SeedAsync(bool demo)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>()
            .SeedAsync(new SeedRequest(demo, "Development", demo ? Password : null));
    }

    [Fact]
    public async Task Reference_then_demo_seeding_is_idempotent_and_complete()
    {
        (await SeedAsync(demo: false)).ReferenceRowsAdded.Should().BePositive();
        (await SeedAsync(demo: false)).Should().Be(new SeedResult(0, 0));

        // Reference data, as designed (§7.1).
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM roles WHERE is_system")).Should().Be(6);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM permissions")).Should().Be(41);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM role_permissions")).Should().Be(83);
        (await fixture.ScalarAsync<string>("SELECT value #>> '{}' FROM system_settings WHERE key = 'currency.default'")).Should().Be("LKR");
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM role_permissions rp JOIN roles r ON r.id = rp.role_id JOIN permissions p ON p.id = rp.permission_id " +
            "WHERE r.name = 'EventOrganizer' AND p.code IN ('venues.read', 'equipment.read')")).Should().Be(2, "decision Q9");

        var stored = await fixture.WithDbAsync(async db => await (
                from rp in db.RolePermissions
                join r in db.Roles on rp.RoleId equals r.Id
                join p in db.Permissions on rp.PermissionId equals p.Id
                select new { Role = r.Name!, p.Code })
            .ToListAsync());
        stored.GroupBy(x => x.Role).ToDictionary(g => g.Key, g => g.Select(x => x.Code).Order().ToList())
            .Should().BeEquivalentTo(ReferenceData.RolePermissions.ToDictionary(kv => kv.Key, kv => kv.Value.Order().ToList()));

        // Demo data (§7.2).
        (await SeedAsync(demo: true)).DemoRowsAdded.Should().BePositive();
        (await SeedAsync(demo: true)).Should().Be(new SeedResult(0, 0));

        (await fixture.ScalarAsync<long>("SELECT count(*) FROM users WHERE normalized_email LIKE '%@EVENTFLOW.TEST'")).Should().Be(9);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM user_profiles")).Should().Be(9);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM venues WHERE slug LIKE 'demo-%'")).Should().Be(6);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM venue_blocks")).Should().Be(1);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM equipment WHERE sku LIKE 'demo-%'")).Should().Be(30);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM equipment WHERE is_serialized")).Should().Be(10);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM users WHERE password_hash IS NULL OR NOT email_confirmed OR NOT lockout_enabled"))
            .Should().Be(0);

        var events = await fixture.WithDbAsync(db => db.Events.Select(e => new { e.Slug, e.Status }).ToListAsync());
        events.Should().HaveCount(10).And.OnlyContain(e => e.Slug.StartsWith("demo-"));
        events.Select(e => e.Status).Should().BeEquivalentTo(
        [
            EventStatus.Draft, EventStatus.Submitted, EventStatus.PlanningFailed, EventStatus.ProposalReady,
            EventStatus.UnderReview, EventStatus.ChangesRequested, EventStatus.Approved, EventStatus.Scheduled,
            EventStatus.Published, EventStatus.Completed,
        ]);

        // Equipment demand (Phase 16): serialized and stock items are used up on the demo events' windows, never beyond capacity.
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM resource_allocations a JOIN equipment q ON q.id = a.equipment_id WHERE a.status = 'Confirmed' AND q.is_serialized " +
            "AND a.quantity >= (SELECT count(*) FROM equipment_units u WHERE u.equipment_id = q.id)")).Should().BePositive("a serialized item is fully used");
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM (SELECT a.event_id, a.equipment_id FROM resource_allocations a JOIN equipment q ON q.id = a.equipment_id " +
            "GROUP BY a.event_id, a.equipment_id, q.is_serialized, q.id, q.total_quantity " +
            "HAVING sum(a.quantity) > CASE WHEN q.is_serialized THEN (SELECT count(*) FROM equipment_units u WHERE u.equipment_id = q.id) ELSE q.total_quantity END) o"))
            .Should().Be(0, "no equipment is allocated beyond its stock");

        // Every event's history ends at its current status.
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM events e WHERE e.status <> (SELECT h.to_status FROM event_status_history h " +
            "WHERE h.event_id = e.id ORDER BY h.changed_at DESC LIMIT 1)")).Should().Be(0);

        // Q1: every amount is in LKR.
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM (SELECT currency FROM venues UNION SELECT currency FROM equipment UNION SELECT currency FROM event_budgets " +
            "UNION SELECT currency FROM ticket_types UNION SELECT currency FROM venue_reservations UNION SELECT currency FROM event_requests " +
            "WHERE currency IS NOT NULL) c WHERE currency <> 'LKR'")).Should().Be(0);

        // Proposals are marked as demo data, not presented as real AI output.
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM ai_proposals WHERE payload ->> 'source' <> 'demo-seed'")).Should().Be(0);

        // Registrations (§7.2): the published event's VIP type is full and has a waitlist; the completed one has check-ins.
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM ticket_types WHERE name = 'VIP' AND sold = capacity")).Should().Be(1);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM waitlist")).Should().Be(2);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM check_ins")).Should().Be(2);
        (await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM event_registrations r JOIN events e ON e.id = r.event_id WHERE e.status = 'Published'")).Should().Be(5);

        // R1: the high-value policy has two distinct approvers on an approved request.
        (await fixture.ScalarAsync<long>(
            "SELECT count(DISTINCT d.approver_id) FROM approval_decisions d JOIN approval_requests r ON r.id = d.request_id " +
            "WHERE r.min_approvals = 2 AND r.status = 'Approved'")).Should().Be(2);
    }
}

/// <summary>Group 11: the demo seed refuses to run outside Development or without a usable password, before touching the database.</summary>
public class DemoSeedGuardTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    [Theory]
    [InlineData("Production", "a-long-enough-password")]
    [InlineData("Staging", "a-long-enough-password")]
    [InlineData("Testing", "a-long-enough-password")]
    [InlineData("Development", null)]
    [InlineData("Development", "")]
    [InlineData("Development", "short")]
    public async Task Demo_seed_is_refused_and_nothing_is_written(string environment, string? password)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();

        var failure = await FluentActions.Awaiting(() => seeder.SeedAsync(new SeedRequest(true, environment, password)))
            .Should().ThrowAsync<InvalidOperationException>();

        if (!string.IsNullOrEmpty(password))
        {
            failure.Which.Message.Should().NotContain(password);
        }

        (await fixture.ScalarAsync<long>("SELECT count(*) FROM roles")).Should().Be(0);
        (await fixture.ScalarAsync<long>("SELECT count(*) FROM users")).Should().Be(0);
    }
}
