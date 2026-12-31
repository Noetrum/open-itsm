using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Cmdb.Migrations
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
                name: "commands",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    patch = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    order = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    roles = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'[]'"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commands", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "configuration_items",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    core_type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    owner_group_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    ext = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    field_sources = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'{}'"),
                    external_source = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    missing_since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    status_before_missing = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    search_vector = table.Column<string>(type: "nvarchar(max)", nullable: true, computedColumnSql: "concat(name, N' ', description)", stored: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_configuration_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "identification_rules",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    rules = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_identification_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "source_precedence",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    sources = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_source_precedence", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "expiry_reminders",
                schema: "cmdb",
                columns: table => new
                {
                    item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    field = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false),
                    stage = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expiry_reminders", x => new { x.item_id, x.field });
                    table.ForeignKey(
                        name: "fk_expiry_reminders_configuration_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "item_sources",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    linked_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    missing_since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    missing_status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true)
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
                name: "relationships",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    target_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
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
                name: "ix_commands_key",
                schema: "cmdb",
                table: "commands",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_commands_type_key_order",
                schema: "cmdb",
                table: "commands",
                columns: new[] { "type_key", "order" });

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_external_source_external_id",
                schema: "cmdb",
                table: "configuration_items",
                columns: new[] { "external_source", "external_id" },
                unique: true,
                filter: "external_source IS NOT NULL AND external_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_last_seen_at",
                schema: "cmdb",
                table: "configuration_items",
                column: "last_seen_at",
                filter: "last_seen_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_name",
                schema: "cmdb",
                table: "configuration_items",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_type_key_status",
                schema: "cmdb",
                table: "configuration_items",
                columns: new[] { "type_key", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_identification_rules_type_key",
                schema: "cmdb",
                table: "identification_rules",
                column: "type_key",
                unique: true);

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
                name: "ix_source_precedence_type_key",
                schema: "cmdb",
                table: "source_precedence",
                column: "type_key",
                unique: true);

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
                name: "commands",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "expiry_reminders",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "identification_rules",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "item_sources",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "relationships",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "source_precedence",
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
