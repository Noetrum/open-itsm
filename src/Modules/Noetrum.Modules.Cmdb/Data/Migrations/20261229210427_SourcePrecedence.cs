using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class SourcePrecedence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "field_sources",
                schema: "cmdb",
                table: "configuration_items",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateTable(
                name: "item_sources",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    external_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    missing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    missing_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_sources", x => x.id);
                    table.ForeignKey(
                        name: "fk_item_sources_configuration_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "source_precedence",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    sources = table.Column<string[]>(type: "text[]", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_source_precedence", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_item_sources_item_id",
                schema: "cmdb",
                table: "item_sources",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_sources_source_external_id",
                schema: "cmdb",
                table: "item_sources",
                columns: new[] { "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_item_sources_source_item_id",
                schema: "cmdb",
                table: "item_sources",
                columns: new[] { "source", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_source_precedence_type_key",
                schema: "cmdb",
                table: "source_precedence",
                column: "type_key",
                unique: true);

            // Data for the new table and column; see the class for why each value is what it is.
            migrationBuilder.Sql(SourcePrecedenceBackfill.Links);
            migrationBuilder.Sql(SourcePrecedenceBackfill.FieldSources);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "item_sources",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "source_precedence",
                schema: "cmdb");

            migrationBuilder.DropColumn(
                name: "field_sources",
                schema: "cmdb",
                table: "configuration_items");
        }
    }
}
