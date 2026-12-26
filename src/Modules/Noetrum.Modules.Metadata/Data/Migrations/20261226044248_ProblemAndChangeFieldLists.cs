using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProblemAndChangeFieldLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_lists",
                columns: new[] { "id", "description", "key", "name" },
                values: new object[,]
                {
                    { new Guid("4e8716cd-7a96-4cf8-b03e-a6ff7c2ce18e"), "Standard changes are pre-approved; normal changes are assessed; emergency changes are expedited.", "change_type", "Change types" },
                    { new Guid("abbd5395-320a-938b-8569-6e70d003c086"), "How a problem was resolved.", "problem_resolution_code", "Problem resolution codes" },
                    { new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), "Categories of changes.", "change_category", "Change categories" },
                    { new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), "How a change ended.", "change_closure_code", "Change closure codes" }
                });

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_list_items",
                columns: new[] { "id", "is_active", "key", "label", "list_id", "parent_key", "sort_order", "state_category" },
                values: new object[,]
                {
                    { new Guid("0307f921-38c9-bb73-48e2-cf68e8d642a1"), true, "network", "Network", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 30, null },
                    { new Guid("069e4a17-01a8-d11d-3ec4-4330d4b620cf"), true, "cancelled", "Cancelled", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 60, null },
                    { new Guid("12ecbd20-d5fd-dc9f-a51a-0ae929b1f0e7"), true, "cancelled", "Cancelled", new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), null, 50, null },
                    { new Guid("189bd1bb-d849-0864-2da4-a2ce8255eeb3"), true, "workaround_accepted", "Workaround accepted", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 30, null },
                    { new Guid("34b10ec7-9e3a-3015-4cc5-a4a09e6a5271"), true, "end_user", "End-user devices", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 50, null },
                    { new Guid("3fa38e35-aee4-868f-96b5-98036d66911d"), true, "unsuccessful", "Unsuccessful", new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), null, 30, null },
                    { new Guid("46fd2dbe-ae00-d563-f9e4-78f51a9142ed"), true, "normal", "Normal", new Guid("4e8716cd-7a96-4cf8-b03e-a6ff7c2ce18e"), null, 20, null },
                    { new Guid("4837df37-4ca2-b9b1-8b42-27e4edd5dcd3"), true, "duplicate", "Duplicate", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 50, null },
                    { new Guid("4f4adc43-0f34-7322-ddc4-84c4def25cd5"), true, "security", "Security", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 40, null },
                    { new Guid("67c83e8e-530c-c0fe-e9ec-892cf6af5c30"), true, "backed_out", "Backed out", new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), null, 40, null },
                    { new Guid("799905b9-14d4-d221-42a2-9a58bfd3671e"), true, "infrastructure", "Infrastructure", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 20, null },
                    { new Guid("7fd52d74-6b22-d334-2ecb-2409a7af5a4d"), true, "successful", "Successful", new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), null, 10, null },
                    { new Guid("9e3ecff0-d02c-5208-b2d1-49fd0498ad31"), true, "application", "Application", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 10, null },
                    { new Guid("ad6c55a5-ec58-6b83-0ac2-77bd049f45d3"), true, "not_reproducible", "Not reproducible", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 40, null },
                    { new Guid("c50e8537-05c5-e1ec-f06b-7ba310cb5ef8"), true, "other", "Other", new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"), null, 60, null },
                    { new Guid("c9312e14-ba79-fdf7-d75d-997932179bea"), true, "emergency", "Emergency", new Guid("4e8716cd-7a96-4cf8-b03e-a6ff7c2ce18e"), null, 30, null },
                    { new Guid("e8020ed7-a7f3-486b-5bdd-3d853f99b631"), true, "standard", "Standard", new Guid("4e8716cd-7a96-4cf8-b03e-a6ff7c2ce18e"), null, 10, null },
                    { new Guid("ea22068d-8999-e953-e0d7-bd3b43e24d8b"), true, "root_cause_fixed", "Root cause fixed", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 10, null },
                    { new Guid("fcfa3c3a-b79f-0a10-059c-f894ce4701e3"), true, "successful_with_issues", "Successful with issues", new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"), null, 20, null },
                    { new Guid("fd43126f-171d-a700-9864-d5b7d59cd1d2"), true, "change_raised", "Fixed by a change", new Guid("abbd5395-320a-938b-8569-6e70d003c086"), null, 20, null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("0307f921-38c9-bb73-48e2-cf68e8d642a1"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("069e4a17-01a8-d11d-3ec4-4330d4b620cf"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("12ecbd20-d5fd-dc9f-a51a-0ae929b1f0e7"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("189bd1bb-d849-0864-2da4-a2ce8255eeb3"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("34b10ec7-9e3a-3015-4cc5-a4a09e6a5271"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3fa38e35-aee4-868f-96b5-98036d66911d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("46fd2dbe-ae00-d563-f9e4-78f51a9142ed"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4837df37-4ca2-b9b1-8b42-27e4edd5dcd3"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4f4adc43-0f34-7322-ddc4-84c4def25cd5"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("67c83e8e-530c-c0fe-e9ec-892cf6af5c30"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("799905b9-14d4-d221-42a2-9a58bfd3671e"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("7fd52d74-6b22-d334-2ecb-2409a7af5a4d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("9e3ecff0-d02c-5208-b2d1-49fd0498ad31"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("ad6c55a5-ec58-6b83-0ac2-77bd049f45d3"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c50e8537-05c5-e1ec-f06b-7ba310cb5ef8"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c9312e14-ba79-fdf7-d75d-997932179bea"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e8020ed7-a7f3-486b-5bdd-3d853f99b631"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("ea22068d-8999-e953-e0d7-bd3b43e24d8b"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fcfa3c3a-b79f-0a10-059c-f894ce4701e3"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fd43126f-171d-a700-9864-d5b7d59cd1d2"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("4e8716cd-7a96-4cf8-b03e-a6ff7c2ce18e"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("abbd5395-320a-938b-8569-6e70d003c086"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("d774db94-9297-86b8-2bc3-0cf3699f4d0c"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("ef3957d3-d613-76b1-5fce-3c33615d0a0d"));
        }
    }
}
