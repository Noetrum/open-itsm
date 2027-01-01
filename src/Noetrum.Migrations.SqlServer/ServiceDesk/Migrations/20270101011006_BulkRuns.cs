using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class BulkRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bulk_runs",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    started_by_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bulk_run_changes",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    run_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    before = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    after = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    undone_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    undone_by_id = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_run_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_bulk_run_changes_bulk_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "servicedesk",
                        principalTable: "bulk_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_run_changes_run_id",
                schema: "servicedesk",
                table: "bulk_run_changes",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_runs_started_at",
                schema: "servicedesk",
                table: "bulk_runs",
                column: "started_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bulk_run_changes",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "bulk_runs",
                schema: "servicedesk");
        }
    }
}
