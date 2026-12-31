using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Integrations.Migrations
{
    /// <inheritdoc />
    public partial class EnrolledAgents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agents",
                schema: "integrations",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    integration_client_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    enrolled_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    blocked_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    key_prefix = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true, collation: "Latin1_General_100_BIN2"),
                    key_hash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: true),
                    key_expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_key_prefix = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true, collation: "Latin1_General_100_BIN2"),
                    next_key_hash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: true),
                    next_key_expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agents", x => x.id);
                    table.ForeignKey(
                        name: "fk_agents_clients_integration_client_id",
                        column: x => x.integration_client_id,
                        principalSchema: "integrations",
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agents_integration_client_id_external_id",
                schema: "integrations",
                table: "agents",
                columns: new[] { "integration_client_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_agents_key_prefix",
                schema: "integrations",
                table: "agents",
                column: "key_prefix",
                unique: true,
                filter: "[key_prefix] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_agents_next_key_prefix",
                schema: "integrations",
                table: "agents",
                column: "next_key_prefix",
                unique: true,
                filter: "[next_key_prefix] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agents",
                schema: "integrations");
        }
    }
}
