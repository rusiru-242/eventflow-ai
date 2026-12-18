using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RunKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "ai_workflows",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "planning");

            // Expand step: every existing run is 'planning' (the column default) except the venue runs of Phase 15,
            // which were marked by a venue_search step row. Nothing is deleted.
            migrationBuilder.Sql(
                """
                UPDATE ai_workflows w SET kind = 'venue_search'
                 WHERE EXISTS (SELECT 1 FROM ai_workflow_steps s
                                WHERE s.workflow_id = w.id AND s.agent = 'venue' AND s.step_key = 'venue_search');
                """);

            migrationBuilder.CreateIndex(
                name: "ux_ai_workflows_one_active_per_event_kind",
                table: "ai_workflows",
                columns: new[] { "event_id", "kind" },
                unique: true,
                filter: "status IN ('Queued', 'Running')");

            migrationBuilder.DropIndex(
                name: "ux_ai_workflows_one_active_per_event",
                table: "ai_workflows");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows",
                sql: "kind IN ('planning', 'venue_search', 'resource_search')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old rule allows one active run per event: keep the newest active run of each event and cancel the
            // others (runs are never deleted), so the old unique index can be rebuilt.
            migrationBuilder.Sql(
                """
                UPDATE ai_workflows w SET status = 'Cancelled', started_at = COALESCE(started_at, now()), finished_at = COALESCE(finished_at, now()),
                       error = COALESCE(error, 'Cancelled by the rollback of the run kind migration.')
                 WHERE w.status IN ('Queued', 'Running')
                   AND EXISTS (SELECT 1 FROM ai_workflows n
                                WHERE n.event_id = w.event_id AND n.status IN ('Queued', 'Running')
                                  AND (n.created_at, n.id) > (w.created_at, w.id));
                """);

            migrationBuilder.DropIndex(
                name: "ux_ai_workflows_one_active_per_event_kind",
                table: "ai_workflows");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_kind",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "ai_workflows");

            migrationBuilder.CreateIndex(
                name: "ux_ai_workflows_one_active_per_event",
                table: "ai_workflows",
                column: "event_id",
                unique: true,
                filter: "status IN ('Queued', 'Running')");
        }
    }
}
