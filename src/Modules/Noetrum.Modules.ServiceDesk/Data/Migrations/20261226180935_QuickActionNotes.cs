using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class QuickActionNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "note_template",
                schema: "servicedesk",
                table: "quick_actions",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "note_visibility",
                schema: "servicedesk",
                table: "quick_actions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Internal");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "note_template",
                schema: "servicedesk",
                table: "quick_actions");

            migrationBuilder.DropColumn(
                name: "note_visibility",
                schema: "servicedesk",
                table: "quick_actions");
        }
    }
}
