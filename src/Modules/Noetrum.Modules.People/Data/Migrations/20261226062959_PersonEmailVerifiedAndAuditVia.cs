using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.People.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonEmailVerifiedAndAuditVia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "email_verified",
                schema: "people",
                table: "persons",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "email_verified",
                schema: "people",
                table: "persons");
        }
    }
}
