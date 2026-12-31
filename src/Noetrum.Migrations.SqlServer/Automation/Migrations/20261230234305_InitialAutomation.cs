using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Automation.Migrations
{
    /// <inheritdoc />
    public partial class InitialAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "automation");

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "automation",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    is_enabled = table.Column<bool>(type: "bit", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    triggers = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'[]'"),
                    condition = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    actions = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    schedule_every_minutes = table.Column<int>(type: "int", nullable: true),
                    schedule_repeat_minutes = table.Column<int>(type: "int", nullable: true),
                    schedule_filter = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    order = table.Column<int>(type: "int", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "runs",
                schema: "automation",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    rule_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    rule_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    message_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    event_type = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    root_rule = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    depth = table.Column<int>(type: "int", nullable: false),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    completed_actions = table.Column<int>(type: "int", nullable: false),
                    detail = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "schedule_states",
                schema: "automation",
                columns: table => new
                {
                    rule_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    last_run_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    cursor_updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    cursor_id = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedule_states", x => x.rule_id);
                    table.ForeignKey(
                        name: "fk_schedule_states_rules_rule_id",
                        column: x => x.rule_id,
                        principalSchema: "automation",
                        principalTable: "rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rules_key",
                schema: "automation",
                table: "rules",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_message_id_rule_id",
                schema: "automation",
                table: "runs",
                columns: new[] { "message_id", "rule_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_root_rule_work_item_id",
                schema: "automation",
                table: "runs",
                columns: new[] { "root_rule", "work_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_runs_rule_id_work_item_id",
                schema: "automation",
                table: "runs",
                columns: new[] { "rule_id", "work_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_runs_rule_key_started_at",
                schema: "automation",
                table: "runs",
                columns: new[] { "rule_key", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_runs_work_item_id_started_at",
                schema: "automation",
                table: "runs",
                columns: new[] { "work_item_id", "started_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "runs",
                schema: "automation");

            migrationBuilder.DropTable(
                name: "schedule_states",
                schema: "automation");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "automation");
        }
    }
}
