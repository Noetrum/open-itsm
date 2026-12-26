using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Automation.Data.Migrations
{
    /// <inheritdoc />
    public partial class RunRootRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "root_rule",
                schema: "automation",
                table: "runs",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_root_rule_work_item_id",
                schema: "automation",
                table: "runs",
                columns: new[] { "root_rule", "work_item_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_runs_root_rule_work_item_id",
                schema: "automation",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "root_rule",
                schema: "automation",
                table: "runs");
        }
    }
}
