using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Audit.Migrations
{
    /// <inheritdoc />
    public partial class AuditVia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "via",
                schema: "audit",
                table: "entries",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "via_reference",
                schema: "audit",
                table: "entries",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "via",
                schema: "audit",
                table: "entries");

            migrationBuilder.DropColumn(
                name: "via_reference",
                schema: "audit",
                table: "entries");
        }
    }
}
