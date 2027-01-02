using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class HomePages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "home_pages",
                schema: "servicedesk",
                columns: table => new
                {
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    dashboard_id = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_home_pages", x => x.person_id);
                    table.ForeignKey(
                        name: "fk_home_pages_dashboards_dashboard_id",
                        column: x => x.dashboard_id,
                        principalSchema: "servicedesk",
                        principalTable: "dashboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_home_pages_dashboard_id",
                schema: "servicedesk",
                table: "home_pages",
                column: "dashboard_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "home_pages",
                schema: "servicedesk");
        }
    }
}
