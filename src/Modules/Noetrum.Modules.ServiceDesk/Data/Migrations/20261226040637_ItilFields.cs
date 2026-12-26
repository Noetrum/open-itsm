using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class ItilFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "category",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "channel",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "due_at",
                schema: "servicedesk",
                table: "work_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "impact",
                schema: "servicedesk",
                table: "work_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "major_incident",
                schema: "servicedesk",
                table: "work_items",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "requested_for_id",
                schema: "servicedesk",
                table: "work_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "resolution_code",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "resolution_notes",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "severity",
                schema: "servicedesk",
                table: "work_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subcategory",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "urgency",
                schema: "servicedesk",
                table: "work_items",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_items_category",
                schema: "servicedesk",
                table: "work_items",
                column: "category");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_requested_for_id",
                schema: "servicedesk",
                table: "work_items",
                column: "requested_for_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_work_items_category",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropIndex(
                name: "ix_work_items_requested_for_id",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "category",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "channel",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "due_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "impact",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "major_incident",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "requested_for_id",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "resolution_code",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "resolution_notes",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "severity",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "subcategory",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "urgency",
                schema: "servicedesk",
                table: "work_items");
        }
    }
}
