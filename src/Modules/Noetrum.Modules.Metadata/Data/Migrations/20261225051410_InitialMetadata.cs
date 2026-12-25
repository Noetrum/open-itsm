using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "metadata");

            migrationBuilder.CreateTable(
                name: "fields",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    field_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_required = table.Column<bool>(type: "boolean", nullable: false),
                    required_when = table.Column<string>(type: "jsonb", nullable: true),
                    options = table.Column<List<string>>(type: "text[]", nullable: false),
                    reference_type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    max_length = table.Column<int>(type: "integer", nullable: true),
                    is_indexed = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fields", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    rule_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    condition = table.Column<string>(type: "jsonb", nullable: false),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    field_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    is_disabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "types",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    parent_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    family = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_abstract = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_types", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fields_type_key_key",
                schema: "metadata",
                table: "fields",
                columns: new[] { "type_key", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rules_type_key_rule_key",
                schema: "metadata",
                table: "rules",
                columns: new[] { "type_key", "rule_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_types_key",
                schema: "metadata",
                table: "types",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_types_parent_key",
                schema: "metadata",
                table: "types",
                column: "parent_key");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fields",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "types",
                schema: "metadata");
        }
    }
}
