using EventFlow.Application.Common;
using EventFlow.Domain.Access;
using EventFlow.Domain.Budgeting;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static EventFlow.IntegrationTests.Infrastructure.TestData;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 8: CHECK constraints reject invalid data with SQLSTATE 23514 and the expected constraint name.</summary>
public class CheckConstraintTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    private const string NewVenue =
        "INSERT INTO venues (id, name, slug, address_line1, city, country, capacity, hourly_rate, currency, time_zone) " +
        "VALUES (gen_random_uuid(), 'V', 'ck-' || substr(md5(random()::text), 1, 10), 'a', 'c', ";

    private const string NewEvent =
        "INSERT INTO events (id, organizer_id, category_id, title, slug, status, time_zone, expected_attendance, visibility, starts_at, ends_at) " +
        "SELECT gen_random_uuid(), (SELECT id FROM users LIMIT 1), (SELECT id FROM event_categories LIMIT 1), 'T', " +
        "'ck-' || substr(md5(random()::text), 1, 10), ";

    private const string FirstBudget = "(SELECT id FROM event_budgets LIMIT 1)";

    public static TheoryData<string, string> Violations => new()
    {
        { "ck_venues_capacity", NewVenue + "'LK', 0, 0, 'LKR', 'UTC')" },
        { "ck_venues_hourly_rate", NewVenue + "'LK', 10, -1, 'LKR', 'UTC')" },
        { "ck_venues_currency_format", NewVenue + "'LK', 10, 0, 'lkr', 'UTC')" },
        { "ck_ticket_types_price", "UPDATE ticket_types SET price = -0.01 WHERE name = 'Standard'" },
        { "ck_venues_country_format", NewVenue + "'lk', 10, 0, 'LKR', 'UTC')" },
        { "ck_events_dates_required", NewEvent + "'Approved', 'UTC', 0, 'Private', NULL, NULL" },
        { "ck_events_dates", NewEvent + "'Draft', 'UTC', 0, 'Private', '2031-01-02', '2031-01-01'" },
        { "ck_events_status_enum", NewEvent + "'Bogus', 'UTC', 0, 'Private', NULL, NULL" },
        { "ck_events_published", NewEvent + "'Published', 'UTC', 0, 'Public', '2031-01-01', '2031-01-02'" },
        {
            "ck_budget_items_amount_consistent",
            "INSERT INTO budget_items (id, budget_id, category, description, quantity, unit_cost, amount, source) " +
            $"VALUES (gen_random_uuid(), {FirstBudget}, 'Other', 'x', 3, 10.01, 30, 'Manual')"
        },
        {
            "ck_budget_items_ai_source",
            "INSERT INTO budget_items (id, budget_id, category, description, quantity, unit_cost, amount, source) " +
            $"VALUES (gen_random_uuid(), {FirstBudget}, 'Other', 'x', 1, 10, 10, 'AIProposal')"
        },
        {
            "ck_venue_reservations_hold",
            "INSERT INTO venue_reservations (id, venue_id, event_id, during, status, price, currency) " +
            "SELECT gen_random_uuid(), (SELECT id FROM venues LIMIT 1), (SELECT id FROM events LIMIT 1), " +
            "tstzrange('2032-01-01', '2032-01-02'), 'Held', 0, 'LKR'"
        },
        {
            "ck_ai_proposal_items_type_shape",
            "INSERT INTO ai_proposal_items (id, proposal_id, item_type, rank) " +
            "SELECT gen_random_uuid(), id, 'Venue', 1 FROM ai_proposals LIMIT 1"
        },
        {
            "ck_approval_decisions_comment",
            "INSERT INTO approval_decisions (id, request_id, approver_id, role_id, decision, is_override, decided_at) " +
            "SELECT gen_random_uuid(), r.id, (SELECT id FROM users WHERE normalized_email = 'ADMIN@EVENTFLOW.TEST'), " +
            "r.required_role_id, 'Reject', false, now() FROM approval_requests r WHERE r.status = 'Pending' LIMIT 1"
        },
        {
            "ck_ticket_types_sold_le_capacity",
            "UPDATE ticket_types SET sold = capacity + 1 WHERE name = 'VIP'"
        },
    };

    [Theory]
    [MemberData(nameof(Violations))]
    public async Task Invalid_data_is_rejected_by_the_named_check(string constraint, string sql)
    {
        await ShouldFailWithAsync(() => fixture.ExecuteAsync(sql), "23514", constraint);
    }

    [Fact]
    public async Task Inconsistent_budget_amount_through_EF_is_classified_as_check_violation()
    {
        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                var budget = await db.EventBudgets.FirstAsync();
                db.BudgetItems.Add(new BudgetItem
                {
                    BudgetId = budget.Id, Category = BudgetCategory.Other, Description = "x",
                    Quantity = 3m, UnitCost = 10.01m, Amount = 30m,
                });
                await db.SaveChangesAsync();
            }),
            "23514");

        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure)
            .Should().Be(DatabaseErrorKind.CheckViolation);
    }
}

/// <summary>Group 9: unique indexes, including the partial ones (soft delete, active registrations, pending approvals).</summary>
public class UniqueConstraintTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    [Fact]
    public async Task Duplicate_permission_code_is_classified_as_duplicate()
    {
        var failure = await ShouldFailSaveWithAsync(
            () => fixture.WithDbAsync(async db =>
            {
                db.Permissions.Add(new Permission { Code = "events.create", Module = "events", Description = "dup" });
                await db.SaveChangesAsync();
            }),
            "23505");

        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure)
            .Should().Be(DatabaseErrorKind.Duplicate);
    }

    [Fact]
    public async Task Venue_slug_is_unique_among_live_venues_and_reusable_after_soft_delete()
    {
        const string copy =
            "INSERT INTO venues (id, name, slug, address_line1, city, country, capacity, hourly_rate, currency, time_zone) " +
            "SELECT gen_random_uuid(), name, slug, address_line1, city, country, capacity, hourly_rate, currency, time_zone " +
            "FROM venues WHERE slug = 'demo-galle-fort-courtyard' AND deleted_at IS NULL";

        await ShouldFailWithAsync(() => fixture.ExecuteAsync(copy), "23505");

        await fixture.ExecuteAsync("UPDATE venues SET deleted_at = now() WHERE slug = 'demo-galle-fort-courtyard'");
        (await fixture.ExecuteAsync(copy.Replace("deleted_at IS NULL", "deleted_at IS NOT NULL", StringComparison.Ordinal)))
            .Should().Be(1);
    }

    [Fact]
    public async Task One_active_registration_per_user_and_event_but_re_registration_after_cancel_is_allowed()
    {
        const string where =
            "FROM event_registrations r WHERE r.status = 'Registered' AND r.user_id = " +
            "(SELECT id FROM users WHERE normalized_email = 'VENUES@EVENTFLOW.TEST')";
        const string duplicate =
            "INSERT INTO event_registrations (id, event_id, user_id, ticket_type_id, status, registered_at) " +
            "SELECT gen_random_uuid(), r.event_id, r.user_id, r.ticket_type_id, 'Registered', now() " + where;

        await ShouldFailWithAsync(() => fixture.ExecuteAsync(duplicate), "23505");

        // Cancel, then register again: allowed (registrations are never deleted).
        await fixture.ExecuteAsync(
            "UPDATE event_registrations SET status = 'Cancelled', cancelled_at = now() WHERE id = (SELECT r.id " + where + ")");
        (await fixture.ExecuteAsync(duplicate.Replace("'Registered' AND", "'Cancelled' AND", StringComparison.Ordinal)))
            .Should().Be(1);
    }

    [Fact]
    public async Task Serial_numbers_are_unique_per_equipment_item_only()
    {
        const string copyUnit =
            "INSERT INTO equipment_units (id, equipment_id, serial_number, status) " +
            "SELECT gen_random_uuid(), {0}, u.serial_number, 'Available' FROM equipment_units u " +
            "JOIN equipment e ON e.id = u.equipment_id WHERE e.sku = 'demo-it-laptop' LIMIT 1";

        await ShouldFailWithAsync(() => fixture.ExecuteAsync(string.Format(null, copyUnit, "u.equipment_id")), "23505");
        (await fixture.ExecuteAsync(string.Format(null, copyUnit, "(SELECT id FROM equipment WHERE sku = 'demo-vid-4k-projector')")))
            .Should().Be(1);
    }

    [Fact]
    public async Task A_ticket_can_be_checked_in_only_once()
    {
        await ShouldFailWithAsync(
            () => fixture.ExecuteAsync(
                "INSERT INTO check_ins (id, ticket_id, checked_in_at, checked_in_by) " +
                "SELECT gen_random_uuid(), ticket_id, now(), checked_in_by FROM check_ins LIMIT 1"),
            "23505");
    }

    [Fact]
    public async Task Only_one_active_ai_workflow_per_event()
    {
        const string queued =
            "INSERT INTO ai_workflows (id, event_id, event_request_id, status, tokens_used) " +
            "SELECT gen_random_uuid(), event_id, event_request_id, 'Queued', 0 FROM ai_workflows " +
            "WHERE event_id = (SELECT id FROM events WHERE slug = 'demo-proposal-ready-design-workshop')";

        (await fixture.ExecuteAsync(queued)).Should().Be(1, "finished workflows do not count as active");
        await ShouldFailWithAsync(() => fixture.ExecuteAsync(queued + " AND status = 'Queued'"), "23505",
            "ux_ai_workflows_one_active_per_event_kind");
        var other = queued.Replace("status, tokens_used)", "status, kind, tokens_used)").Replace("'Queued', 0 FROM", "'Queued', 'venue_search', 0 FROM") + " LIMIT 1";
        (await fixture.ExecuteAsync(other)).Should().Be(1, "another kind may run side by side");
    }

    [Fact]
    public async Task Only_one_pending_approval_request_per_event()
    {
        await ShouldFailWithAsync(
            () => fixture.ExecuteAsync(
                "INSERT INTO approval_requests (id, event_id, proposal_id, policy_id, required_role_id, min_approvals, status, requested_by, requested_at) " +
                "SELECT gen_random_uuid(), event_id, proposal_id, policy_id, required_role_id, min_approvals, 'Pending', requested_by, now() " +
                "FROM approval_requests WHERE status = 'Pending' LIMIT 1"),
            "23505",
            "ux_approval_requests_one_pending_per_event");
    }
}
