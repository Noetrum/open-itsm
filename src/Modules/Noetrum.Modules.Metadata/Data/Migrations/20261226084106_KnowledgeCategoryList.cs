using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class KnowledgeCategoryList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_lists",
                columns: new[] { "id", "description", "key", "name" },
                values: new object[] { new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), "Topics knowledge articles are filed under.", "knowledge_category", "Knowledge categories" });

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_list_items",
                columns: new[] { "id", "is_active", "key", "label", "list_id", "parent_key", "sort_order", "state_category" },
                values: new object[,]
                {
                    { new Guid("12a8f2dd-8b89-b79b-1cdc-bace8d27279c"), true, "email", "Email and collaboration", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 50, null },
                    { new Guid("519982f3-fdf3-c695-bd98-6fe0c79d1055"), true, "software", "Software", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 20, null },
                    { new Guid("53ef6336-ca60-9aab-7ac2-429330e5f17b"), true, "policies", "Policies", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 70, null },
                    { new Guid("6c436b15-b197-d777-c5ec-e0434d8f7615"), true, "how_to", "How-to guides", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 60, null },
                    { new Guid("83004067-b4ad-3fa5-4b76-25a43e411dd5"), true, "hardware", "Hardware", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 10, null },
                    { new Guid("837334f7-bae8-282a-f981-eaa6113a7230"), true, "network", "Network", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 30, null },
                    { new Guid("85bd535c-da89-669b-2bdf-763af816a6f1"), true, "access", "Access and accounts", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 40, null },
                    { new Guid("dedddd01-3b64-b526-4d04-100024b2ae34"), true, "other", "Other", new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"), null, 80, null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("12a8f2dd-8b89-b79b-1cdc-bace8d27279c"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("519982f3-fdf3-c695-bd98-6fe0c79d1055"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("53ef6336-ca60-9aab-7ac2-429330e5f17b"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("6c436b15-b197-d777-c5ec-e0434d8f7615"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("83004067-b4ad-3fa5-4b76-25a43e411dd5"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("837334f7-bae8-282a-f981-eaa6113a7230"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("85bd535c-da89-669b-2bdf-763af816a6f1"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("dedddd01-3b64-b526-4d04-100024b2ae34"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("ac642e46-25bd-7e2c-0856-fa60170a6839"));
        }
    }
}
