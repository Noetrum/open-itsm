using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.EmailIntake.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialEmailIntake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "email_intake");

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "email_intake",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    mailbox_key = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    message_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    person_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_messages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_messages_mailbox_key_message_key",
                schema: "email_intake",
                table: "messages",
                columns: new[] { "mailbox_key", "message_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_messages_person_id_processed_at",
                schema: "email_intake",
                table: "messages",
                columns: new[] { "person_id", "processed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_messages_processed_at",
                schema: "email_intake",
                table: "messages",
                column: "processed_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "messages",
                schema: "email_intake");
        }
    }
}
