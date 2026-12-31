using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Sla.Migrations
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    time_zone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    always_open = table.Column<bool>(type: "bit", nullable: false),
                    hours = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    holidays = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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
                    event_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    category = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true)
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
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    initial_category = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    policy_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    policy_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    policy_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_BIN2")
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    is_enabled = table.Column<bool>(type: "bit", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    condition = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    order = table.Column<int>(type: "int", nullable: false),
                    response_minutes = table.Column<int>(type: "int", nullable: true),
                    resolution_minutes = table.Column<int>(type: "int", nullable: true),
                    calendar_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    target = table.Column<long>(type: "bigint", nullable: false),
                    calendar_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    elapsed_before = table.Column<long>(type: "bigint", nullable: false),
                    running_since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    met_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    warn_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    warned_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    breached_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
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
