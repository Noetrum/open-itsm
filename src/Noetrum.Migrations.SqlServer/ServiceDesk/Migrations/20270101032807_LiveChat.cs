using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.ServiceDesk.Migrations
{
    /// <inheritdoc />
    public partial class LiveChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "chat_id",
                schema: "servicedesk",
                table: "notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "chat_sequence",
                schema: "servicedesk",
                table: "notes",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "chat_availability",
                schema: "servicedesk",
                columns: table => new
                {
                    person_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chat_availability", x => x.person_id);
                });

            migrationBuilder.CreateTable(
                name: "chat_teams",
                schema: "servicedesk",
                columns: table => new
                {
                    group_id = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chat_teams", x => x.group_id);
                });

            migrationBuilder.CreateTable(
                name: "chats",
                schema: "servicedesk",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    work_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    requester_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    agent_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    end_reason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    waiting_since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_sequence = table.Column<int>(type: "int", nullable: false),
                    requester_seen_sequence = table.Column<int>(type: "int", nullable: false),
                    requester_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    agent_seen_sequence = table.Column<int>(type: "int", nullable: false),
                    agent_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chats", x => x.id);
                    table.ForeignKey(
                        name: "fk_chats_work_items_work_item_id",
                        column: x => x.work_item_id,
                        principalSchema: "servicedesk",
                        principalTable: "work_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_notes_chat_id_chat_sequence",
                schema: "servicedesk",
                table: "notes",
                columns: new[] { "chat_id", "chat_sequence" },
                unique: true,
                filter: "chat_id IS NOT NULL AND chat_sequence IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_chats_requester_id",
                schema: "servicedesk",
                table: "chats",
                column: "requester_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_chats_work_item_id",
                schema: "servicedesk",
                table: "chats",
                column: "work_item_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_chats_work_item_id_started_at",
                schema: "servicedesk",
                table: "chats",
                columns: new[] { "work_item_id", "started_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_notes_chats_chat_id",
                schema: "servicedesk",
                table: "notes",
                column: "chat_id",
                principalSchema: "servicedesk",
                principalTable: "chats",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_notes_chats_chat_id",
                schema: "servicedesk",
                table: "notes");

            migrationBuilder.DropTable(
                name: "chat_availability",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "chat_teams",
                schema: "servicedesk");

            migrationBuilder.DropTable(
                name: "chats",
                schema: "servicedesk");

            migrationBuilder.DropIndex(
                name: "ix_notes_chat_id_chat_sequence",
                schema: "servicedesk",
                table: "notes");

            migrationBuilder.DropColumn(
                name: "chat_id",
                schema: "servicedesk",
                table: "notes");

            migrationBuilder.DropColumn(
                name: "chat_sequence",
                schema: "servicedesk",
                table: "notes");
        }
    }
}
