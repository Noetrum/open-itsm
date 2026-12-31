using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Cmdb.Migrations
{
    /// <inheritdoc />
    public partial class FullTextSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateFullTextCatalog("cmdb");
            migrationBuilder.CreateFullTextIndex("cmdb", "configuration_items", "search_vector", "name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropFullTextIndex("cmdb", "configuration_items");
            migrationBuilder.DropFullTextCatalog("cmdb");
        }
    }
}
