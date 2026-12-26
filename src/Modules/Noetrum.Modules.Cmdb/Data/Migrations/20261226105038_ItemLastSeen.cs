using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Cmdb.Data.Migrations
{
    /// <inheritdoc />
    public partial class ItemLastSeen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_seen_at",
                schema: "cmdb",
                table: "configuration_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_configuration_items_last_seen_at",
                schema: "cmdb",
                table: "configuration_items",
                column: "last_seen_at",
                filter: "last_seen_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_configuration_items_last_seen_at",
                schema: "cmdb",
                table: "configuration_items");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                schema: "cmdb",
                table: "configuration_items");
        }
    }
}
