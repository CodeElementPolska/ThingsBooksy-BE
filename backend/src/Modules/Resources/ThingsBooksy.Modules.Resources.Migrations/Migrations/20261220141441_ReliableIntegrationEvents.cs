using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThingsBooksy.Modules.Resources.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ReliableIntegrationEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "group_member_read_models",
                schema: "resources");

            migrationBuilder.DropTable(
                name: "group_read_models",
                schema: "resources");

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "resources",
                table: "Outbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "resources",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "resources",
                table: "Outbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "resources",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "resources",
                table: "Inbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "resources",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "resources",
                table: "Inbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "resources",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "group_copies",
                schema: "resources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Data = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_copies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "resources",
                table: "Outbox",
                columns: new[] { "SentAt", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "group_copies",
                schema: "resources");

            migrationBuilder.DropIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "resources",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "resources",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "resources",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "resources",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "resources",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "resources",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "resources",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "resources",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "resources",
                table: "Inbox");

            migrationBuilder.CreateTable(
                name: "group_member_read_models",
                schema: "resources",
                columns: table => new
                {
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_member_read_models", x => new { x.GroupId, x.UserId });
                });

            migrationBuilder.CreateTable(
                name: "group_read_models",
                schema: "resources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_read_models", x => x.Id);
                });
        }
    }
}
