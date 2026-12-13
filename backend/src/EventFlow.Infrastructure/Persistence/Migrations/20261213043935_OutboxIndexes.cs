using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 09. <c>ix_outbox_messages_approval_reminder</c>: the approval reminder job looks up earlier reminders by
    /// <c>payload-&gt;&gt;'approvalRequestId'</c> (twice per pending request); with 200 000 outbox rows that was a parallel
    /// sequential scan (15 ms per lookup) and is an index scan (0.05 ms) with this partial expression index. EF cannot
    /// model expression indexes, so it is raw SQL. <c>ix_outbox_messages_processed_at</c>: the retention job deletes
    /// the oldest processed rows in batches without scanning the table.
    /// </summary>
    public partial class OutboxIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_processed_at",
                table: "outbox_messages",
                column: "processed_at",
                filter: "processed_at IS NOT NULL");

            migrationBuilder.Sql(
                "CREATE INDEX ix_outbox_messages_approval_reminder ON outbox_messages " +
                "((payload->>'approvalRequestId'), occurred_at) WHERE type = 'approval.reminder';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_outbox_messages_approval_reminder;");

            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_processed_at",
                table: "outbox_messages");
        }
    }
}
