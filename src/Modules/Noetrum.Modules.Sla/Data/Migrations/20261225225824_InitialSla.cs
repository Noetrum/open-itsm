using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Sla.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sla");

            migrationBuilder.CreateTable(
                name: "calendars",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    always_open = table.Column<bool>(type: "boolean", nullable: false),
                    hours = table.Column<string>(type: "jsonb", nullable: false),
                    holidays = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_calendars", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "item_events",
                schema: "sla",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_events", x => x.event_id);
                });

            migrationBuilder.CreateTable(
                name: "items",
                schema: "sla",
                columns: table => new
                {
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    initial_category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    policy_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    policy_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_items", x => x.work_item_id);
                });

            migrationBuilder.CreateTable(
                name: "policies",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    condition = table.Column<string>(type: "jsonb", nullable: true),
                    order = table.Column<int>(type: "integer", nullable: false),
                    response_minutes = table.Column<int>(type: "integer", nullable: true),
                    resolution_minutes = table.Column<int>(type: "integer", nullable: true),
                    calendar_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_policies", x => x.id);
                    table.ForeignKey(
                        name: "fk_policies_calendars_calendar_id",
                        column: x => x.calendar_id,
                        principalSchema: "sla",
                        principalTable: "calendars",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "timers",
                schema: "sla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    target = table.Column<TimeSpan>(type: "interval", nullable: false),
                    calendar_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    elapsed_before = table.Column<TimeSpan>(type: "interval", nullable: false),
                    running_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    met_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    warn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    warned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    breached_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_timers", x => x.id);
                    table.ForeignKey(
                        name: "fk_timers_calendars_calendar_id",
                        column: x => x.calendar_id,
                        principalSchema: "sla",
                        principalTable: "calendars",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timers_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "sla",
                        principalTable: "items",
                        principalColumn: "work_item_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_calendars_key",
                schema: "sla",
                table: "calendars",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_item_events_occurred_at",
                schema: "sla",
                table: "item_events",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_item_events_work_item_id_occurred_at",
                schema: "sla",
                table: "item_events",
                columns: new[] { "work_item_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_policies_calendar_id",
                schema: "sla",
                table: "policies",
                column: "calendar_id");

            migrationBuilder.CreateIndex(
                name: "ix_policies_key",
                schema: "sla",
                table: "policies",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_timers_calendar_id",
                schema: "sla",
                table: "timers",
                column: "calendar_id");

            migrationBuilder.CreateIndex(
                name: "ix_timers_due_at",
                schema: "sla",
                table: "timers",
                column: "due_at",
                filter: "breached_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_timers_warn_at",
                schema: "sla",
                table: "timers",
                column: "warn_at",
                filter: "warned_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_timers_work_item_id_kind",
                schema: "sla",
                table: "timers",
                columns: new[] { "work_item_id", "kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "item_events",
                schema: "sla");

            migrationBuilder.DropTable(
                name: "policies",
                schema: "sla");

            migrationBuilder.DropTable(
                name: "timers",
                schema: "sla");

            migrationBuilder.DropTable(
                name: "calendars",
                schema: "sla");

            migrationBuilder.DropTable(
                name: "items",
                schema: "sla");
        }
    }
}
