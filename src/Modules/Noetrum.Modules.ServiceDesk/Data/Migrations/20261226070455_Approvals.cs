using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class Approvals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "approval_policies",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    core_type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    change_type = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    stages = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "approvals",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    policy_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    policy_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    stages = table.Column<string>(type: "jsonb", nullable: false),
                    current_stage = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approvals", x => x.id);
                    table.ForeignKey(
                        name: "fk_approvals_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approval_approvers",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    approval_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<int>(type: "integer", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_approvers", x => x.id);
                    table.ForeignKey(
                        name: "fk_approval_approvers_approvals_approval_id",
                        column: x => x.approval_id,
                        principalSchema: "servicedesk",
                        principalTable: "approvals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approval_decisions",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    approval_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<int>(type: "integer", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    verdict = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_decisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_approval_decisions_approvals_approval_id",
                        column: x => x.approval_id,
                        principalSchema: "servicedesk",
                        principalTable: "approvals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "servicedesk",
                table: "approval_policies",
                columns: new[] { "id", "change_type", "core_type_key", "created_at", "description", "is_active", "key", "name", "revision", "stages", "updated_at" },
                values: new object[,]
                {
                    { new Guid("0194f3c0-0000-7000-8000-0000000000a1"), "normal", "change", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Assessed by the team doing the work, then authorized by the change advisory board.", true, "normal_change", "Normal change", 1, "[{\"key\":\"team\",\"name\":\"Team approval\",\"source\":\"AssignmentGroup\",\"groupKey\":null,\"personId\":null},{\"key\":\"cab\",\"name\":\"Change advisory board\",\"source\":\"Group\",\"groupKey\":\"cab\",\"personId\":null}]", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0194f3c0-0000-7000-8000-0000000000a2"), "emergency", "change", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Authorized quickly by the emergency change advisory board.", true, "emergency_change", "Emergency change", 1, "[{\"key\":\"ecab\",\"name\":\"Emergency change advisory board\",\"source\":\"Group\",\"groupKey\":\"ecab\",\"personId\":null}]", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_approvers_approval_id_stage_person_id",
                schema: "servicedesk",
                table: "approval_approvers",
                columns: new[] { "approval_id", "stage", "person_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_approvers_person_id",
                schema: "servicedesk",
                table: "approval_approvers",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_decisions_approval_id_stage_person_id",
                schema: "servicedesk",
                table: "approval_decisions",
                columns: new[] { "approval_id", "stage", "person_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_policies_key",
                schema: "servicedesk",
                table: "approval_policies",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_policies_one_active",
                schema: "servicedesk",
                table: "approval_policies",
                columns: new[] { "core_type_key", "change_type" },
                unique: true,
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "ix_approvals_one_pending",
                schema: "servicedesk",
                table: "approvals",
                column: "work_item_id",
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_approvals_work_item_id_id",
                schema: "servicedesk",
                table: "approvals",
                columns: new[] { "work_item_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_approvers",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approval_decisions",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approval_policies",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approvals",
                schema: "servicedesk");
        }
    }
}
