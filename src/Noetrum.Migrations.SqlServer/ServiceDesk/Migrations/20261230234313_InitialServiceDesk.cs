using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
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
                name: "approval_policies",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    core_type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    change_type = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    stages = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    revision = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_policies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "escalation_destinations",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    client_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    key = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    is_active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_escalation_destinations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "saved_views",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    owner_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    filter = table.Column<string>(type: "nvarchar(max)", maxLength: 4096, nullable: false, collation: "Latin1_General_100_BIN2"),
                    search = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    sort = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    group_by = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_views", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "work_item_commands",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    patch = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    order = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    note_template = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    note_visibility = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Internal"),
                    roles = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'[]'"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_item_commands", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "work_items",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "NEXT VALUE FOR servicedesk.work_item_number_seq"),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    core_type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(max)", maxLength: 32000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    status = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    state_category = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    priority = table.Column<int>(type: "int", nullable: false),
                    requester_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    assignee_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    assignment_group_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ext = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    category = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    subcategory = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    channel = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    severity = table.Column<int>(type: "int", nullable: true),
                    impact = table.Column<int>(type: "int", nullable: true),
                    urgency = table.Column<int>(type: "int", nullable: true),
                    major_incident = table.Column<bool>(type: "bit", nullable: true),
                    resolution_code = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    resolution_notes = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    requested_for_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    business_justification = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    root_cause = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    workaround = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    known_error = table.Column<bool>(type: "bit", nullable: true),
                    change_type = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    risk = table.Column<int>(type: "int", nullable: true),
                    planned_start_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    planned_end_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    implementation_plan = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    backout_plan = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    test_plan = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    search_vector = table.Column<string>(type: "nvarchar(max)", nullable: true, computedColumnSql: "concat(title, N' ', description)", stored: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "catalog_items",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    summary = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    category = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    icon = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true, collation: "Latin1_General_100_BIN2"),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    assignment_group_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    priority = table.Column<int>(type: "int", nullable: false),
                    approval_policy_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    requires_justification = table.Column<bool>(type: "bit", nullable: false),
                    questions = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    tasks = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'[]'"),
                    order = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_catalog_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_catalog_items_approval_policies_approval_policy_id",
                        column: x => x.approval_policy_id,
                        principalSchema: "servicedesk",
                        principalTable: "approval_policies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_episodes",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    alert_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    suppressed = table.Column<bool>(type: "bit", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_episodes", x => x.id);
                    table.ForeignKey(
                        name: "fk_alert_episodes_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approvals",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    policy_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    policy_revision = table.Column<int>(type: "int", nullable: false),
                    policy_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    policy_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    stages = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    current_stage = table.Column<int>(type: "int", nullable: false),
                    status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    requested_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    request_comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    requested_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    stage_started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_reminded_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    reminders_sent = table.Column<int>(type: "int", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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
                name: "catalog_requests",
                schema: "servicedesk",
                columns: table => new
                {
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    catalog_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    item_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    item_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    approval_policy_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    answers = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_catalog_requests", x => x.work_item_id);
                    table.ForeignKey(
                        name: "fk_catalog_requests_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "escalations",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    destination_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(max)", maxLength: 20000, nullable: false, collation: "Latin1_General_100_BIN2"),
                    requested_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    problem = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_BIN2"),
                    issue_id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_BIN2"),
                    issue_key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_BIN2"),
                    issue_url = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    issue_status = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Latin1_General_100_BIN2"),
                    issue_state = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    issue_changed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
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

            migrationBuilder.CreateTable(
                name: "external_refs",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_refs", x => x.id);
                    table.ForeignKey(
                        name: "fk_external_refs_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fulfilment_steps",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    position = table.Column<int>(type: "int", nullable: false),
                    title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    assignment_group_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    task_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    problem = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fulfilment_steps", x => x.id);
                    table.ForeignKey(
                        name: "fk_fulfilment_steps_work_items_task_id",
                        column: x => x.task_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_fulfilment_steps_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notes",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    body = table.Column<string>(type: "nvarchar(max)", maxLength: 32000, nullable: false, collation: "Latin1_General_100_BIN2"),
                    visibility = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    author_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    author_rule = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    search_vector = table.Column<string>(type: "nvarchar(max)", nullable: true, computedColumnSql: "body", stored: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notes", x => x.id);
                    table.ForeignKey(
                        name: "fk_notes_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "work_item_relations",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    target_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_by_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_item_relations", x => x.id);
                    table.ForeignKey(
                        name: "fk_work_item_relations_work_items_source_id",
                        column: x => x.source_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_work_item_relations_work_items_target_id",
                        column: x => x.target_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "approval_approvers",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    approval_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    stage = table.Column<int>(type: "int", nullable: false),
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false)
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
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    approval_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    stage = table.Column<int>(type: "int", nullable: false),
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    verdict = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    decided_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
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
                    { new byte[] { 1, 148, 243, 192, 0, 0, 112, 0, 128, 0, 0, 0, 0, 0, 0, 161 }, "normal", "change", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Assessed by the team doing the work, then authorized by the change advisory board.", true, "normal_change", "Normal change", 1, "[{\"key\":\"team\",\"name\":\"Team approval\",\"source\":\"AssignmentGroup\",\"groupKey\":null,\"personId\":null},{\"key\":\"cab\",\"name\":\"Change advisory board\",\"source\":\"Group\",\"groupKey\":\"cab\",\"personId\":null}]", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new byte[] { 1, 148, 243, 192, 0, 0, 112, 0, 128, 0, 0, 0, 0, 0, 0, 162 }, "emergency", "change", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Authorized quickly by the emergency change advisory board.", true, "emergency_change", "Emergency change", 1, "[{\"key\":\"ecab\",\"name\":\"Emergency change advisory board\",\"source\":\"Group\",\"groupKey\":\"ecab\",\"personId\":null}]", new DateTimeOffset(new DateTime(2026, 12, 26, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.CreateIndex(
                name: "ix_alert_episodes_source_alert_key_opened_at",
                schema: "servicedesk",
                table: "alert_episodes",
                columns: new[] { "source", "alert_key", "opened_at" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_episodes_source_external_id",
                schema: "servicedesk",
                table: "alert_episodes",
                columns: new[] { "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_alert_episodes_work_item_id",
                schema: "servicedesk",
                table: "alert_episodes",
                column: "work_item_id");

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
                filter: "is_active = 1 AND change_type IS NOT NULL");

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

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_approval_policy_id",
                schema: "servicedesk",
                table: "catalog_items",
                column: "approval_policy_id");

            migrationBuilder.CreateIndex(
                name: "ix_catalog_items_key",
                schema: "servicedesk",
                table: "catalog_items",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_catalog_requests_approval_policy_id",
                schema: "servicedesk",
                table: "catalog_requests",
                column: "approval_policy_id");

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

            migrationBuilder.CreateIndex(
                name: "ix_external_refs_source_external_id",
                schema: "servicedesk",
                table: "external_refs",
                columns: new[] { "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_external_refs_work_item_id_source",
                schema: "servicedesk",
                table: "external_refs",
                columns: new[] { "work_item_id", "source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_fulfilment_steps_task_id",
                schema: "servicedesk",
                table: "fulfilment_steps",
                column: "task_id",
                unique: true,
                filter: "[task_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fulfilment_steps_work_item_id_position",
                schema: "servicedesk",
                table: "fulfilment_steps",
                columns: new[] { "work_item_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notes_work_item_id_id",
                schema: "servicedesk",
                table: "notes",
                columns: new[] { "work_item_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_saved_views_owner_id_name",
                schema: "servicedesk",
                table: "saved_views",
                columns: new[] { "owner_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_item_commands_key",
                schema: "servicedesk",
                table: "work_item_commands",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_item_commands_type_key_order",
                schema: "servicedesk",
                table: "work_item_commands",
                columns: new[] { "type_key", "order" });

            migrationBuilder.CreateIndex(
                name: "ix_work_item_relations_source_id_kind_target_id",
                schema: "servicedesk",
                table: "work_item_relations",
                columns: new[] { "source_id", "kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_item_relations_target_id",
                schema: "servicedesk",
                table: "work_item_relations",
                column: "target_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_assignee_id",
                schema: "servicedesk",
                table: "work_items",
                column: "assignee_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_assignment_group_id",
                schema: "servicedesk",
                table: "work_items",
                column: "assignment_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_category",
                schema: "servicedesk",
                table: "work_items",
                column: "category");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_created_at",
                schema: "servicedesk",
                table: "work_items",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_created_by_id",
                schema: "servicedesk",
                table: "work_items",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_number",
                schema: "servicedesk",
                table: "work_items",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_items_requested_for_id",
                schema: "servicedesk",
                table: "work_items",
                column: "requested_for_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_requester_id",
                schema: "servicedesk",
                table: "work_items",
                column: "requester_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_resolved_at",
                schema: "servicedesk",
                table: "work_items",
                column: "resolved_at",
                filter: "resolved_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_work_items_state_category_core_type_key",
                schema: "servicedesk",
                table: "work_items",
                columns: new[] { "state_category", "core_type_key" });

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
                name: "alert_episodes",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approval_approvers",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approval_decisions",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "catalog_items",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "catalog_requests",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "escalations",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "external_refs",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "fulfilment_steps",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "notes",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "saved_views",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "work_item_commands",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "work_item_relations",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approvals",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "approval_policies",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "escalation_destinations",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "work_items",
                schema: "servicedesk");

            migrationBuilder.DropSequence(
                name: "work_item_number_seq",
                schema: "servicedesk");
        }
    }
}
