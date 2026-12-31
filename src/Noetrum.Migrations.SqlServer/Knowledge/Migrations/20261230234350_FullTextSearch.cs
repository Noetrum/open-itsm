using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Knowledge.Migrations
{
    /// <inheritdoc />
    public partial class FullTextSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateFullTextCatalog("knowledge");
            migrationBuilder.CreateFullTextIndex("knowledge", "articles", "search_vector", "title", "summary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropFullTextIndex("knowledge", "articles");
            migrationBuilder.DropFullTextCatalog("knowledge");
        }
    }
}
