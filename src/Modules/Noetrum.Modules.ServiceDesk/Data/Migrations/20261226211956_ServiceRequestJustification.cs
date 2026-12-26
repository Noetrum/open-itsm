using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceRequestJustification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "business_justification",
                schema: "servicedesk",
                table: "work_items",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "business_justification",
                schema: "servicedesk",
                table: "work_items");
        }
    }
}
