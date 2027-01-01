using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    is_enabled = table.Column<bool>(type: "bit", nullable: false),
                    ticket = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    recurrence = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    due_after_days = table.Column<int>(type: "int", nullable: true),
                    skip_while_open = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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
                    recurring_ticket_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    next_run_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_run_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    last_problem = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_BIN2"),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recurring_ticket_states", x => x.recurring_ticket_id);
                    table.ForeignKey(
                        name: "fk_recurring_ticket_states_recurring_tickets_recurring_ticket_id",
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
