using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConfigurationItemExternalIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "external_id",
                schema: "cmdb",
                table: "configuration_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "external_source",
                schema: "cmdb",
                table: "configuration_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_external_source_external_id",
                schema: "cmdb",
                table: "configuration_items",
                columns: new[] { "external_source", "external_id" },
                unique: true,
                filter: "external_source IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_configuration_items_external_source_external_id",
                schema: "cmdb",
                table: "configuration_items");

            migrationBuilder.DropColumn(
                name: "external_id",
                schema: "cmdb",
                table: "configuration_items");

            migrationBuilder.DropColumn(
                name: "external_source",
                schema: "cmdb",
                table: "configuration_items");
        }
    }
}
