using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class RuleKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "message",
                schema: "metadata",
                table: "rules",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "condition",
                schema: "metadata",
                table: "rules",
                type: "jsonb",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "jsonb");

            migrationBuilder.AddColumn<List<string>>(
                name: "allowed_options",
                schema: "metadata",
                table: "rules",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<string>(
                name: "assignments",
                schema: "metadata",
                table: "rules",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "value",
                schema: "metadata",
                table: "rules",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "metadata",
                table: "rules",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "allowed_options",
                schema: "metadata",
                table: "rules");

            migrationBuilder.DropColumn(
                name: "assignments",
                schema: "metadata",
                table: "rules");

            migrationBuilder.DropColumn(
                name: "value",
                schema: "metadata",
                table: "rules");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "metadata",
                table: "rules");

            migrationBuilder.AlterColumn<string>(
                name: "message",
                schema: "metadata",
                table: "rules",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "condition",
                schema: "metadata",
                table: "rules",
                type: "jsonb",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);
        }
    }
}
