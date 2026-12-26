using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProblemAndChangeFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "backout_plan",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "change_type",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "implementation_plan",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "known_error",
                schema: "servicedesk",
                table: "work_items",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "planned_end_at",
                schema: "servicedesk",
                table: "work_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "planned_start_at",
                schema: "servicedesk",
                table: "work_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "risk",
                schema: "servicedesk",
                table: "work_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "root_cause",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "test_plan",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "workaround",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "backout_plan",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "change_type",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "implementation_plan",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "known_error",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "planned_end_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "planned_start_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "risk",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "root_cause",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "test_plan",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "workaround",
                schema: "servicedesk",
                table: "work_items");
        }
    }
}
