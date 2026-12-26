using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Automation.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleCursor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cursor_id",
                schema: "automation",
                table: "schedule_states",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cursor_updated_at",
                schema: "automation",
                table: "schedule_states",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cursor_id",
                schema: "automation",
                table: "schedule_states");

            migrationBuilder.DropColumn(
                name: "cursor_updated_at",
                schema: "automation",
                table: "schedule_states");
        }
    }
}
