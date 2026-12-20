using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 18, from EXPLAIN ANALYZE on 200 000 events, 1 000 000 audit rows and 150 000 budget lines (docs/PERFORMANCE_REPORT.md).
    /// Three indexes, no data change: <c>ix_audit_logs_occurred_at_id</c> (newest-first audit screen: 52 ms parallel seq scan + sort,
    /// 0.09 ms in index order), <c>ix_events_starts_at_id</c> (staff event list: 23 ms, 0.13 ms), <c>ix_budget_items_live_amount</c>
    /// (covering index for the sum of a budget's live lines: index-only scan, over-limit filter 500 ms, 166 ms).
    /// Plain CREATE INDEX inside the migration transaction, like the earlier index migrations: on a small database it builds in
    /// milliseconds. On a large live table run the three statements by hand as CREATE INDEX CONCURRENTLY first (same names,
    /// outside a transaction) and the migration then only records itself: it is written with IF NOT EXISTS for that reason.
    /// </summary>
    public partial class ListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_audit_logs_occurred_at_id ON audit_logs (occurred_at DESC, id DESC);");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_events_starts_at_id ON events (starts_at DESC, id) WHERE deleted_at IS NULL;");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_budget_items_live_amount ON budget_items (budget_id) INCLUDE (amount) WHERE removed_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_budget_items_live_amount;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_events_starts_at_id;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_audit_logs_occurred_at_id;");
        }
    }
}
