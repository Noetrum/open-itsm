using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class RecurringTickets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recurring_tickets",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    ticket = table.Column<string>(type: "jsonb", nullable: false),
                    recurrence = table.Column<string>(type: "jsonb", nullable: false),
                    due_after_days = table.Column<int>(type: "integer", nullable: true),
                    skip_while_open = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recurring_tickets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "recurring_ticket_states",
                schema: "servicedesk",
                columns: table => new
                {
                    recurring_ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_work_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_problem = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recurring_ticket_states", x => x.recurring_ticket_id);
                    table.ForeignKey(
                        name: "fk_recurring_ticket_states_recurring_tickets_recurring_ticket_",
                        column: x => x.recurring_ticket_id,
                        principalSchema: "servicedesk",
                        principalTable: "recurring_tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_ticket_states_next_run_at",
                schema: "servicedesk",
                table: "recurring_ticket_states",
                column: "next_run_at");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tickets_name",
                schema: "servicedesk",
                table: "recurring_tickets",
                column: "name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recurring_ticket_states",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "recurring_tickets",
                schema: "servicedesk");
        }
    }
}
