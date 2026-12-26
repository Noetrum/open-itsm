using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class IdentificationRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "identification_rules",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    rules = table.Column<string[]>(type: "text[]", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_identification_rules", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_ext",
                schema: "cmdb",
                table: "configuration_items",
                column: "ext")
                .Annotation("Npgsql:IndexMethod", "GIN")
                .Annotation("Npgsql:IndexOperators", new[] { "jsonb_path_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_identification_rules_type_key",
                schema: "cmdb",
                table: "identification_rules",
                column: "type_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "identification_rules",
                schema: "cmdb");

            migrationBuilder.DropIndex(
                name: "ix_configuration_items_ext",
                schema: "cmdb",
                table: "configuration_items");
        }
    }
}
