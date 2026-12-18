using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BudgetCheckKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows",
                sql: "kind IN ('planning', 'venue_search', 'resource_search', 'budget_check')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Runs are never deleted. Active budget runs are cancelled, then every budget run is relabelled 'planning'
            // (history kept; they carry no plan, so nothing can be accepted from them) so the old rule holds.
            migrationBuilder.Sql(
                """
                UPDATE ai_workflows SET status = 'Cancelled', started_at = COALESCE(started_at, now()), finished_at = COALESCE(finished_at, now()),
                       error = COALESCE(error, 'Cancelled by the rollback of the budget check migration.')
                 WHERE kind = 'budget_check' AND status IN ('Queued', 'Running');
                UPDATE ai_workflows SET kind = 'planning' WHERE kind = 'budget_check';
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows",
                sql: "kind IN ('planning', 'venue_search', 'resource_search')");
        }
    }
}
