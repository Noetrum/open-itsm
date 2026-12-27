using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.People.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonManager : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "manager_id",
                schema: "people",
                table: "persons",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_persons_manager_id",
                schema: "people",
                table: "persons",
                column: "manager_id");

            migrationBuilder.AddForeignKey(
                name: "fk_persons_persons_manager_id",
                schema: "people",
                table: "persons",
                column: "manager_id",
                principalSchema: "people",
                principalTable: "persons",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_persons_persons_manager_id",
                schema: "people",
                table: "persons");

            migrationBuilder.DropIndex(
                name: "ix_persons_manager_id",
                schema: "people",
                table: "persons");

            migrationBuilder.DropColumn(
                name: "manager_id",
                schema: "people",
                table: "persons");
        }
    }
}
