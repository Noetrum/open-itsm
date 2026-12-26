using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Automation.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScheduledRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "schedule_every_minutes",
                schema: "automation",
                table: "rules",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "schedule_filter",
                schema: "automation",
                table: "rules",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "schedule_states",
                schema: "automation",
                columns: table => new
                {
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                name: "ix_runs_rule_id_work_item_id",
                schema: "automation",
                table: "runs",
                columns: new[] { "rule_id", "work_item_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "schedule_states",
                schema: "automation");

            migrationBuilder.DropIndex(
                name: "ix_runs_rule_id_work_item_id",
                schema: "automation",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "schedule_every_minutes",
                schema: "automation",
                table: "rules");

            migrationBuilder.DropColumn(
                name: "schedule_filter",
                schema: "automation",
                table: "rules");
        }
    }
}
