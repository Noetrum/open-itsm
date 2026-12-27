using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.People.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonDirectorySource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "directory_source",
                schema: "people",
                table: "persons",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "manager_from_directory",
                schema: "people",
                table: "persons",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_persons_directory_source_id",
                schema: "people",
                table: "persons",
                columns: new[] { "directory_source", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_persons_directory_source_id",
                schema: "people",
                table: "persons");

            migrationBuilder.DropColumn(
                name: "directory_source",
                schema: "people",
                table: "persons");

            migrationBuilder.DropColumn(
                name: "manager_from_directory",
                schema: "people",
                table: "persons");
        }
    }
}
