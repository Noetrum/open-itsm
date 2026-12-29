using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class Escalations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "escalation_destinations",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_escalation_destinations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "escalations",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    problem = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    issue_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issue_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issue_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    issue_status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issue_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    issue_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_escalations", x => x.id);
                    table.ForeignKey(
                        name: "fk_escalations_escalation_destinations_destination_id",
                        column: x => x.destination_id,
                        principalSchema: "servicedesk",
                        principalTable: "escalation_destinations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_escalations_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_escalation_destinations_client_id_key",
                schema: "servicedesk",
                table: "escalation_destinations",
                columns: new[] { "client_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_escalations_destination_id_status_id",
                schema: "servicedesk",
                table: "escalations",
                columns: new[] { "destination_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_escalations_one_pending",
                schema: "servicedesk",
                table: "escalations",
                columns: new[] { "work_item_id", "destination_id" },
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_escalations_work_item_id_id",
                schema: "servicedesk",
                table: "escalations",
                columns: new[] { "work_item_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "escalations",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "escalation_destinations",
                schema: "servicedesk");
        }
    }
}
