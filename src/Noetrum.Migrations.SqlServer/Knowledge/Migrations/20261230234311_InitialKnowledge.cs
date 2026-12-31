using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Knowledge.Migrations
{
    /// <inheritdoc />
    public partial class InitialKnowledge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "knowledge");

            migrationBuilder.CreateSequence(
                name: "article_number_seq",
                schema: "knowledge");

            migrationBuilder.CreateTable(
                name: "articles",
                schema: "knowledge",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "NEXT VALUE FOR knowledge.article_number_seq"),
                    title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    summary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_BIN2"),
                    body = table.Column<string>(type: "nvarchar(max)", maxLength: 100000, nullable: false, collation: "Latin1_General_100_BIN2"),
                    audience = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    category_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    author_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    published_by_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    search_vector = table.Column<string>(type: "nvarchar(max)", nullable: true, computedColumnSql: "concat(title, N' ', summary, N' ', body)", stored: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_articles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "article_revisions",
                schema: "knowledge",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    article_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    number = table.Column<int>(type: "int", nullable: false),
                    title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    summary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_BIN2"),
                    body = table.Column<string>(type: "nvarchar(max)", maxLength: 100000, nullable: false, collation: "Latin1_General_100_BIN2"),
                    audience = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    category_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    author_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    published_by_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_article_revisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_article_revisions_articles_article_id",
                        column: x => x.article_id,
                        principalSchema: "knowledge",
                        principalTable: "articles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "work_item_links",
                schema: "knowledge",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    article_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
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
                name: "ix_article_revisions_article_id_number",
                schema: "knowledge",
                table: "article_revisions",
                columns: new[] { "article_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_article_revisions_one_open",
                schema: "knowledge",
                table: "article_revisions",
                column: "article_id",
                unique: true,
                filter: "status IN ('Draft', 'InReview')");

            migrationBuilder.CreateIndex(
                name: "ix_articles_category_key",
                schema: "knowledge",
                table: "articles",
                column: "category_key");

            migrationBuilder.CreateIndex(
                name: "ix_articles_number",
                schema: "knowledge",
                table: "articles",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_articles_status_audience",
                schema: "knowledge",
                table: "articles",
                columns: new[] { "status", "audience" });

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
                name: "article_revisions",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "work_item_links",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "articles",
                schema: "knowledge");

            migrationBuilder.DropSequence(
                name: "article_number_seq",
                schema: "knowledge");
        }
    }
}
