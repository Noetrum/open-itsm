using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Integrations.Data.Migrations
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    integration_client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    enrolled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    blocked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    key_prefix = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    key_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                    key_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_key_prefix = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    next_key_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                    next_key_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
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
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_agents_next_key_prefix",
                schema: "integrations",
                table: "agents",
                column: "next_key_prefix",
                unique: true);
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
