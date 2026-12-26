using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.People.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonSubjectIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_persons_subject",
                schema: "people",
                table: "persons",
                column: "subject");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_persons_subject",
                schema: "people",
                table: "persons");
        }
    }
}
