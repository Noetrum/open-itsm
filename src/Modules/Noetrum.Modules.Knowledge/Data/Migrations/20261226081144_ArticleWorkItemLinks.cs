using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Knowledge.Data.Migrations
{
    /// <inheritdoc />
    public partial class ArticleWorkItemLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_item_links",
                schema: "knowledge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    article_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_item_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_work_item_links_articles_article_id",
                        column: x => x.article_id,
                        principalSchema: "knowledge",
                        principalTable: "articles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_work_item_links_article_id",
                schema: "knowledge",
                table: "work_item_links",
                column: "article_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_item_links_work_item_id_article_id",
                schema: "knowledge",
                table: "work_item_links",
                columns: new[] { "work_item_id", "article_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "work_item_links",
                schema: "knowledge");
        }
    }
}
