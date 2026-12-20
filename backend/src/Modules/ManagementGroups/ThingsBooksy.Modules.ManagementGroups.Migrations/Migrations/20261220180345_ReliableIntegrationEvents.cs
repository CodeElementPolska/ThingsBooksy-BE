using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThingsBooksy.Modules.ManagementGroups.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ReliableIntegrationEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_read_models",
                schema: "management_groups");

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "management_groups",
                table: "Outbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "management_groups",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "management_groups",
                table: "Outbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "management_groups",
                table: "Outbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Version",
                schema: "management_groups",
                table: "ManagementGroups",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                schema: "management_groups",
                table: "Inbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                schema: "management_groups",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                schema: "management_groups",
                table: "Inbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                schema: "management_groups",
                table: "Inbox",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "user_copies",
                schema: "management_groups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Data = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_copies", x => x.Id);
                });

            migrationBuilder.Sql("CREATE UNIQUE INDEX \"IX_user_copies_Data_Email\" ON management_groups.user_copies (lower(\"Data\"->>'Email'));");

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "management_groups",
                table: "Outbox",
                columns: new[] { "SentAt", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX management_groups.\"IX_user_copies_Data_Email\";");

            migrationBuilder.DropTable(
                name: "user_copies",
                schema: "management_groups");

            migrationBuilder.DropIndex(
                name: "IX_Outbox_SentAt_CreatedAt",
                schema: "management_groups",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "management_groups",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "management_groups",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "management_groups",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "management_groups",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "Version",
                schema: "management_groups",
                table: "ManagementGroups");

            migrationBuilder.DropColumn(
                name: "Attempts",
                schema: "management_groups",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "FailedAt",
                schema: "management_groups",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "LastError",
                schema: "management_groups",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                schema: "management_groups",
                table: "Inbox");

            migrationBuilder.CreateTable(
                name: "user_read_models",
                schema: "management_groups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_read_models", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_read_models_Email",
                schema: "management_groups",
                table: "user_read_models",
                column: "Email",
                unique: true);
        }
    }
}
