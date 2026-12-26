using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Knowledge.Data.Migrations
{
    /// <inheritdoc />
    public partial class ArticleCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "category_key",
                schema: "knowledge",
                table: "articles",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category_key",
                schema: "knowledge",
                table: "article_revisions",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_articles_category_key",
                schema: "knowledge",
                table: "articles",
                column: "category_key");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_articles_category_key",
                schema: "knowledge",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "category_key",
                schema: "knowledge",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "category_key",
                schema: "knowledge",
                table: "article_revisions");
        }
    }
}
