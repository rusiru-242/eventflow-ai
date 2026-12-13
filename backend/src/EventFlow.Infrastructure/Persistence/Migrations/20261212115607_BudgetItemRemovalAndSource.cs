using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BudgetItemRemovalAndSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "removed_at",
                table: "budget_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "removed_by",
                table: "budget_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_ref",
                table: "budget_items",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_budget_items_removed_by",
                table: "budget_items",
                column: "removed_by");

            migrationBuilder.CreateIndex(
                name: "ux_budget_items_budget_id_source_ref",
                table: "budget_items",
                columns: new[] { "budget_id", "source_ref" },
                unique: true,
                filter: "source_ref IS NOT NULL AND removed_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_budget_items_removed",
                table: "budget_items",
                sql: "(removed_at IS NULL) = (removed_by IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_budget_items_users_removed_by",
                table: "budget_items",
                column: "removed_by",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_budget_items_users_removed_by",
                table: "budget_items");

            migrationBuilder.DropIndex(
                name: "ix_budget_items_removed_by",
                table: "budget_items");

            migrationBuilder.DropIndex(
                name: "ux_budget_items_budget_id_source_ref",
                table: "budget_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_budget_items_removed",
                table: "budget_items");

            migrationBuilder.DropColumn(
                name: "removed_at",
                table: "budget_items");

            migrationBuilder.DropColumn(
                name: "removed_by",
                table: "budget_items");

            migrationBuilder.DropColumn(
                name: "source_ref",
                table: "budget_items");
        }
    }
}
