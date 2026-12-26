using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReportIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_work_items_created_at",
                schema: "servicedesk",
                table: "work_items",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_resolved_at",
                schema: "servicedesk",
                table: "work_items",
                column: "resolved_at",
                filter: "resolved_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_state_category_core_type_key",
                schema: "servicedesk",
                table: "work_items",
                columns: new[] { "state_category", "core_type_key" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_work_items_created_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropIndex(
                name: "ix_work_items_resolved_at",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropIndex(
                name: "ix_work_items_state_category_core_type_key",
                schema: "servicedesk",
                table: "work_items");
        }
    }
}
