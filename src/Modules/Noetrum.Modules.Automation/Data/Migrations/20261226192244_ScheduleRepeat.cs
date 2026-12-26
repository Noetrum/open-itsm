using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Automation.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleRepeat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "schedule_repeat_minutes",
                schema: "automation",
                table: "rules",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "schedule_repeat_minutes",
                schema: "automation",
                table: "rules");
        }
    }
}
