using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class SoftwareLicences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "licences",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    purchases = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_licences", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "licensed_products",
                schema: "cmdb",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    licence_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_licensed_products", x => x.id);
                    table.ForeignKey(
                        name: "fk_licensed_products_licences_licence_id",
                        column: x => x.licence_id,
                        principalSchema: "cmdb",
                        principalTable: "licences",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_licensed_products_software_titles_title_id",
                        column: x => x.title_id,
                        principalSchema: "cmdb",
                        principalTable: "software_titles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_licensed_products_licence_id",
                schema: "cmdb",
                table: "licensed_products",
                column: "licence_id");

            migrationBuilder.CreateIndex(
                name: "ix_licensed_products_title_id",
                schema: "cmdb",
                table: "licensed_products",
                column: "title_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "licensed_products",
                schema: "cmdb");

            migrationBuilder.DropTable(
                name: "licences",
                schema: "cmdb");
        }
    }
}
