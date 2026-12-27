using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.ServiceDesk.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_items",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    summary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    category = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    icon = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    type_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    assignment_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    approval_policy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requires_justification = table.Column<bool>(type: "boolean", nullable: false),
                    questions = table.Column<string>(type: "jsonb", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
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
                name: "catalog_requests",
                schema: "servicedesk",
                columns: table => new
                {
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    item_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    approval_policy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    answers = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_items",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "catalog_requests",
                schema: "servicedesk");
        }
    }
}
