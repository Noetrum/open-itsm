using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCmdb : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "cmdb");

            migrationBuilder.CreateTable(
                name: "configuration_items",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    core_type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    owner_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ext = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    search_vector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true, computedColumnSql: "setweight(to_tsvector('simple', name), 'A') || setweight(to_tsvector('simple', coalesce(description, '')), 'B')", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_configuration_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "relationships",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_relationships", x => x.id);
                    table.CheckConstraint("ck_relationships_not_self", "source_id <> target_id");
                    table.ForeignKey(
                        name: "fk_relationships_configuration_items_source_id",
                        column: x => x.source_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_relationships_configuration_items_target_id",
                        column: x => x.target_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_item_links",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_item_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_work_item_links_configuration_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_name",
                schema: "cmdb",
                table: "configuration_items",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_search_vector",
                schema: "cmdb",
                table: "configuration_items",
                column: "search_vector")
                .Annotation("Npgsql:IndexMethod", "GIN");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_type_key_status",
                schema: "cmdb",
                table: "configuration_items",
                columns: new[] { "type_key", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_relationships_source_id_kind_target_id",
                schema: "cmdb",
                table: "relationships",
                columns: new[] { "source_id", "kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_relationships_target_id",
                schema: "cmdb",
                table: "relationships",
                column: "target_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_item_links_item_id",
                schema: "cmdb",
                table: "work_item_links",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_item_links_work_item_id_item_id",
                schema: "cmdb",
                table: "work_item_links",
                columns: new[] { "work_item_id", "item_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "relationships",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "work_item_links",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "configuration_items",
                schema: "cmdb");
        }
    }
}
