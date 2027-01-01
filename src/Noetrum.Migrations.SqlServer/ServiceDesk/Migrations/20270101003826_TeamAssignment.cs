using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class TeamAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "assigned_at",
                schema: "servicedesk",
                table: "work_items",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assignment_pauses",
                schema: "servicedesk",
                columns: table => new
                {
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assignment_pauses", x => x.person_id);
                });

            migrationBuilder.CreateTable(
                name: "team_assignments",
                schema: "servicedesk",
                columns: table => new
                {
                    group_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    mode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_team_assignments", x => x.group_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_work_items_assignment_group_id_assignee_id_assigned_at",
                schema: "servicedesk",
                table: "work_items",
                columns: new[] { "assignment_group_id", "assignee_id", "assigned_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assignment_pauses",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "team_assignments",
                schema: "servicedesk");

            migrationBuilder.DropIndex(
                name: "ix_work_items_assignment_group_id_assignee_id_assigned_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "assigned_at",
                schema: "servicedesk",
                table: "work_items");
        }
    }
}
