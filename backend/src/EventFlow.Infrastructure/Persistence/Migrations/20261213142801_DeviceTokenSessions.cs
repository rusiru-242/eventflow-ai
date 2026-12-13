using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceTokenSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_device_tokens_user_id",
                table: "device_tokens");

            migrationBuilder.DropIndex(
                name: "ux_device_tokens_token",
                table: "device_tokens");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_tokens_platform_enum",
                table: "device_tokens");

            migrationBuilder.AlterColumn<string>(
                name: "token",
                table: "device_tokens",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512);

            migrationBuilder.AddColumn<DateTime>(
                name: "revoked_at",
                table: "device_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "session_id",
                table: "device_tokens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "token_hash",
                table: "device_tokens",
                type: "bytea",
                nullable: false,
                defaultValue: new byte[0]);

            // Rows written before this migration (none by the application) get their hash; Web is no longer a platform.
            migrationBuilder.Sql("DELETE FROM device_tokens WHERE platform = 'Web';");
            migrationBuilder.Sql("UPDATE device_tokens SET token_hash = sha256(convert_to(token, 'UTF8'));");

            migrationBuilder.CreateIndex(
                name: "ix_device_tokens_session_id",
                table: "device_tokens",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_device_tokens_token_hash",
                table: "device_tokens",
                column: "token_hash");

            migrationBuilder.CreateIndex(
                name: "ux_device_tokens_user_id_token_hash",
                table: "device_tokens",
                columns: new[] { "user_id", "token_hash" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_tokens_platform_enum",
                table: "device_tokens",
                sql: "platform IN ('Android', 'iOS')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Revoked rows have no token; phones register again after a rollback.
            migrationBuilder.Sql("DELETE FROM device_tokens;");

            migrationBuilder.DropIndex(
                name: "ix_device_tokens_session_id",
                table: "device_tokens");

            migrationBuilder.DropIndex(
                name: "ix_device_tokens_token_hash",
                table: "device_tokens");

            migrationBuilder.DropIndex(
                name: "ux_device_tokens_user_id_token_hash",
                table: "device_tokens");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_tokens_platform_enum",
                table: "device_tokens");

            migrationBuilder.DropColumn(
                name: "revoked_at",
                table: "device_tokens");

            migrationBuilder.DropColumn(
                name: "session_id",
                table: "device_tokens");

            migrationBuilder.DropColumn(
                name: "token_hash",
                table: "device_tokens");

            migrationBuilder.AlterColumn<string>(
                name: "token",
                table: "device_tokens",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_device_tokens_user_id",
                table: "device_tokens",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_device_tokens_token",
                table: "device_tokens",
                column: "token",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_tokens_platform_enum",
                table: "device_tokens",
                sql: "platform IN ('Android', 'iOS', 'Web')");
        }
    }
}
