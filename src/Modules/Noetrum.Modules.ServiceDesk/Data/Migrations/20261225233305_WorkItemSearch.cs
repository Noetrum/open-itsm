using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class WorkItemSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_vector",
                schema: "servicedesk",
                table: "work_items",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple', title || ' ' || coalesce(description, ''))",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_vector",
                schema: "servicedesk",
                table: "notes",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple', body)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_items_search_vector",
                schema: "servicedesk",
                table: "work_items",
                column: "search_vector")
                .Annotation("Npgsql:IndexMethod", "GIN");

            migrationBuilder.CreateIndex(
                name: "ix_notes_search_vector",
                schema: "servicedesk",
                table: "notes",
                column: "search_vector")
                .Annotation("Npgsql:IndexMethod", "GIN");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_work_items_search_vector",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropIndex(
                name: "ix_notes_search_vector",
                schema: "servicedesk",
                table: "notes");

            migrationBuilder.DropColumn(
                name: "search_vector",
                schema: "servicedesk",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "search_vector",
                schema: "servicedesk",
                table: "notes");
        }
    }
}
