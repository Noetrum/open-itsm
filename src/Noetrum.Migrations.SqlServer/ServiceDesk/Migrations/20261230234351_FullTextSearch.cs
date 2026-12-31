using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class FullTextSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateFullTextCatalog("servicedesk");
            migrationBuilder.CreateFullTextIndex("servicedesk", "work_items", "search_vector");
            migrationBuilder.CreateFullTextIndex("servicedesk", "notes", "search_vector");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropFullTextIndex("servicedesk", "notes");
            migrationBuilder.DropFullTextIndex("servicedesk", "work_items");
            migrationBuilder.DropFullTextCatalog("servicedesk");
        }
    }
}
