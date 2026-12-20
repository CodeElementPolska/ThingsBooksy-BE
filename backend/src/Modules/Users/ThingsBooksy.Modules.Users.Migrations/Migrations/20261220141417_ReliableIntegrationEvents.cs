using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThingsBooksy.Modules.Users.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ReliableIntegrationEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "users",
                table: "Outbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "users",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "users",
                table: "Outbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "users",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "users",
                table: "Inbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "users",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "users",
                table: "Inbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "users",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "users",
                table: "Outbox",
                columns: new[] { "SentAt", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "users",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "users",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "users",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "users",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "users",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "users",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "users",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "users",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "users",
                table: "Inbox");
        }
    }
}
