using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class InstalledSoftware : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "software_inventories",
                schema: "cmdb",
                columns: table => new
                {
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_software_inventories", x => x.item_id);
                    table.ForeignKey(
                        name: "fk_software_inventories_configuration_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "software_titles",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_name = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(name)", stored: true),
                    publisher = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_software_titles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "installed_software",
                schema: "cmdb",
                columns: table => new
                {
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_installed_software", x => new { x.item_id, x.title_id, x.version });
                    table.ForeignKey(
                        name: "fk_installed_software_configuration_items_item_id",
                        column: x => x.item_id,
                        principalSchema: "cmdb",
                        principalTable: "configuration_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_installed_software_software_titles_title_id",
                        column: x => x.title_id,
                        principalSchema: "cmdb",
                        principalTable: "software_titles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_installed_software_title_id_version",
                schema: "cmdb",
                table: "installed_software",
                columns: new[] { "title_id", "version" });

            migrationBuilder.CreateIndex(
                name: "ix_software_titles_name_publisher",
                schema: "cmdb",
                table: "software_titles",
                columns: new[] { "name", "publisher" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_software_titles_sort_name_id",
                schema: "cmdb",
                table: "software_titles",
                columns: new[] { "sort_name", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installed_software",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "software_inventories",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "software_titles",
                schema: "cmdb");
        }
    }
}
