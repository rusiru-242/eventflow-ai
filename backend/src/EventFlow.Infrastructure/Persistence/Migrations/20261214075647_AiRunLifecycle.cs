using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiRunLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_status_enum",
                table: "ai_workflows");

            migrationBuilder.AddColumn<int>(
                name: "attempt_count",
                table: "ai_workflows",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "correlation_id",
                table: "ai_workflows",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "dispatch_id",
                table: "ai_workflows",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "progress_percent",
                table: "ai_workflows",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "progress_step",
                table: "ai_workflows",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_attempt_count",
                table: "ai_workflows",
                sql: "attempt_count >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_progress_percent",
                table: "ai_workflows",
                sql: "progress_percent BETWEEN 0 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_status_enum",
                table: "ai_workflows",
                sql: "status IN ('Queued', 'Running', 'Succeeded', 'Failed', 'TimedOut', 'Cancelled', 'AwaitingReview')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_attempt_count",
                table: "ai_workflows");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_progress_percent",
                table: "ai_workflows");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ai_workflows_status_enum",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "attempt_count",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "correlation_id",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "dispatch_id",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "progress_percent",
                table: "ai_workflows");

            migrationBuilder.DropColumn(
                name: "progress_step",
                table: "ai_workflows");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ai_workflows_status_enum",
                table: "ai_workflows",
                sql: "status IN ('Queued', 'Running', 'Succeeded', 'Failed', 'TimedOut', 'Cancelled')");
        }
    }
}
