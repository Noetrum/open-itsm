using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameQuickActionsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_quick_actions",
                schema: "servicedesk",
                table: "quick_actions");

            migrationBuilder.RenameTable(
                name: "quick_actions",
                schema: "servicedesk",
                newName: "work_item_commands",
                newSchema: "servicedesk");

            migrationBuilder.RenameIndex(
                name: "ix_quick_actions_type_key_order",
                schema: "servicedesk",
                table: "work_item_commands",
                newName: "ix_work_item_commands_type_key_order");

            migrationBuilder.RenameIndex(
                name: "ix_quick_actions_key",
                schema: "servicedesk",
                table: "work_item_commands",
                newName: "ix_work_item_commands_key");

            migrationBuilder.AddPrimaryKey(
                name: "pk_work_item_commands",
                schema: "servicedesk",
                table: "work_item_commands",
                column: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_work_item_commands",
                schema: "servicedesk",
                table: "work_item_commands");

            migrationBuilder.RenameTable(
                name: "work_item_commands",
                schema: "servicedesk",
                newName: "quick_actions",
                newSchema: "servicedesk");

            migrationBuilder.RenameIndex(
                name: "ix_work_item_commands_type_key_order",
                schema: "servicedesk",
                table: "quick_actions",
                newName: "ix_quick_actions_type_key_order");

            migrationBuilder.RenameIndex(
                name: "ix_work_item_commands_key",
                schema: "servicedesk",
                table: "quick_actions",
                newName: "ix_quick_actions_key");

            migrationBuilder.AddPrimaryKey(
                name: "pk_quick_actions",
                schema: "servicedesk",
                table: "quick_actions",
                column: "id");
        }
    }
}
