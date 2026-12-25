using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialServiceDesk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "servicedesk");

            migrationBuilder.CreateSequence(
                name: "work_item_number_seq",
                schema: "servicedesk");

            migrationBuilder.CreateTable(
                name: "work_items",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('servicedesk.work_item_number_seq')"),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    core_type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(32000)", maxLength: 32000, nullable: true),
                    status = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    state_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    requester_subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    created_by_subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    assignee_subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    assignment_group = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ext = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_items", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_work_items_assignee_subject",
                schema: "servicedesk",
                table: "work_items",
                column: "assignee_subject");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_assignment_group",
                schema: "servicedesk",
                table: "work_items",
                column: "assignment_group");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_created_by_subject",
                schema: "servicedesk",
                table: "work_items",
                column: "created_by_subject");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_number",
                schema: "servicedesk",
                table: "work_items",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_items_requester_subject",
                schema: "servicedesk",
                table: "work_items",
                column: "requester_subject");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_status",
                schema: "servicedesk",
                table: "work_items",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_type_key",
                schema: "servicedesk",
                table: "work_items",
                column: "type_key");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "work_items",
                schema: "servicedesk");

            migrationBuilder.DropSequence(
                name: "work_item_number_seq",
                schema: "servicedesk");
        }
    }
}
