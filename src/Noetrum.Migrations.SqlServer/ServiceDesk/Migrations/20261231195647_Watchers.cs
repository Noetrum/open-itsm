using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class Watchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "watchers",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    added_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_watchers", x => x.id);
                    table.ForeignKey(
                        name: "fk_watchers_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_watchers_person_id_work_item_id",
                schema: "servicedesk",
                table: "watchers",
                columns: new[] { "person_id", "work_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_watchers_work_item_id_person_id",
                schema: "servicedesk",
                table: "watchers",
                columns: new[] { "work_item_id", "person_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "watchers",
                schema: "servicedesk");
        }
    }
}
