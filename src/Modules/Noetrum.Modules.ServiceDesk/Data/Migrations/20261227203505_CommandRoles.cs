using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class CommandRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "roles",
                schema: "servicedesk",
                table: "work_item_commands",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "roles",
                schema: "servicedesk",
                table: "work_item_commands");
        }
    }
}
