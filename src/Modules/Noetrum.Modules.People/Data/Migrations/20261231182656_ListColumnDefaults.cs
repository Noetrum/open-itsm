using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.People.Data.Migrations
{
    /// <inheritdoc />
    public partial class ListColumnDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "list_column_defaults",
                schema: "people",
                columns: table => new
                {
                    list = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    columns = table.Column<string>(type: "character varying(3030)", maxLength: 3030, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_list_column_defaults", x => x.list);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "list_column_defaults",
                schema: "people");
        }
    }
}
