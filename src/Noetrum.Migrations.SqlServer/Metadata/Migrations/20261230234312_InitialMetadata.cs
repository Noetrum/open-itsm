using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Migrations.SqlServer.Metadata.Migrations
{
    /// <inheritdoc />
    public partial class InitialMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "metadata");

            migrationBuilder.CreateTable(
                name: "fields",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    field_type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    is_required = table.Column<bool>(type: "bit", nullable: false),
                    required_when = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    options = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    list_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    reference_type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    max_length = table.Column<int>(type: "int", nullable: true),
                    is_indexed = table.Column<bool>(type: "bit", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fields", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "lifecycles",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    status_list_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    initial_status = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    transitions = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lifecycles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    rule_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    condition = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_BIN2"),
                    field_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2"),
                    value = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    assignments = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    allowed_options = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValueSql: "N'[]'"),
                    priority = table.Column<int>(type: "int", nullable: false),
                    is_disabled = table.Column<bool>(type: "bit", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "types",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    parent_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    family = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    is_abstract = table.Column<bool>(type: "bit", nullable: false),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "value_lists",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_KS_WS_SC"),
                    description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Latin1_General_100_BIN2"),
                    version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_value_lists", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "value_list_items",
                schema: "metadata",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    list_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_BIN2"),
                    label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    state_category = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    parent_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_value_list_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_value_list_items_value_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "metadata",
                        principalTable: "value_lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_lists",
                columns: new[] { "id", "description", "key", "name" },
                values: new object[,]
                {
                    { new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, "Categories of incidents.", "incident_category", "Incident categories" },
                    { new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "Subcategories of incidents, each under a category.", "incident_subcategory", "Incident subcategories" },
                    { new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, "Categories of service requests.", "request_category", "Request categories" },
                    { new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "Subcategories of service requests, each under a category.", "request_subcategory", "Request subcategories" },
                    { new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, "How a work item was raised.", "work_item_channel", "Channels" },
                    { new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, "How an incident was resolved.", "incident_resolution_code", "Incident resolution codes" },
                    { new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, "How a service request was completed.", "request_fulfilment_code", "Request fulfilment codes" },
                    { new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, "How a problem was resolved.", "problem_resolution_code", "Problem resolution codes" },
                    { new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, "Categories of changes.", "change_category", "Change categories" },
                    { new byte[] { 78, 135, 22, 205, 122, 150, 76, 248, 176, 62, 166, 255, 124, 44, 225, 142 }, "Standard changes are pre-approved; normal changes are assessed; emergency changes are expedited.", "change_type", "Change types" },
                    { new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, "Topics knowledge articles are filed under.", "knowledge_category", "Knowledge categories" },
                    { new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, "How a change ended.", "change_closure_code", "Change closure codes" }
                });

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_list_items",
                columns: new[] { "id", "is_active", "key", "label", "list_id", "parent_key", "sort_order", "state_category" },
                values: new object[,]
                {
                    { new byte[] { 218, 238, 64, 206, 44, 158, 24, 103, 121, 139, 64, 231, 211, 125, 198, 121 }, true, "hardware", "Hardware", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 10, null },
                    { new byte[] { 72, 55, 223, 55, 76, 162, 185, 177, 139, 66, 39, 228, 237, 213, 220, 211 }, true, "duplicate", "Duplicate", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 50, null },
                    { new byte[] { 173, 108, 85, 165, 236, 88, 107, 131, 10, 194, 119, 189, 4, 159, 69, 211 }, true, "not_reproducible", "Not reproducible", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 40, null },
                    { new byte[] { 24, 155, 209, 187, 216, 73, 8, 100, 45, 164, 162, 206, 130, 85, 238, 179 }, true, "workaround_accepted", "Workaround accepted", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 30, null },
                    { new byte[] { 253, 67, 18, 111, 23, 29, 167, 0, 152, 100, 213, 183, 213, 156, 209, 210 }, true, "change_raised", "Fixed by a change", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 20, null },
                    { new byte[] { 234, 34, 6, 141, 137, 153, 233, 83, 224, 215, 189, 59, 67, 226, 77, 139 }, true, "root_cause_fixed", "Root cause fixed", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 10, null },
                    { new byte[] { 31, 11, 206, 222, 239, 2, 169, 198, 238, 237, 1, 251, 250, 221, 4, 125 }, true, "cancelled", "Cancelled", new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, null, 50, null },
                    { new byte[] { 228, 151, 70, 77, 71, 68, 95, 170, 215, 197, 125, 13, 90, 136, 73, 197 }, true, "duplicate", "Duplicate", new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, null, 40, null },
                    { new byte[] { 62, 194, 97, 10, 46, 127, 117, 167, 128, 167, 233, 186, 230, 44, 68, 111 }, true, "rejected", "Rejected", new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, null, 30, null },
                    { new byte[] { 222, 126, 30, 178, 120, 9, 119, 64, 125, 130, 147, 195, 166, 39, 251, 47 }, true, "partially_fulfilled", "Partially fulfilled", new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, null, 20, null },
                    { new byte[] { 221, 136, 205, 53, 112, 7, 114, 149, 27, 11, 107, 125, 189, 139, 19, 216 }, true, "fulfilled", "Fulfilled", new byte[] { 126, 104, 79, 34, 104, 3, 214, 16, 85, 20, 177, 129, 84, 86, 255, 207 }, null, 10, null },
                    { new byte[] { 208, 171, 40, 148, 218, 238, 69, 69, 85, 82, 99, 87, 113, 27, 97, 227 }, true, "cancelled", "Cancelled", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 60, null },
                    { new byte[] { 139, 113, 233, 146, 119, 27, 198, 116, 15, 34, 59, 40, 198, 220, 216, 223 }, true, "duplicate", "Duplicate", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 50, null },
                    { new byte[] { 151, 238, 223, 165, 121, 90, 176, 248, 180, 183, 9, 64, 91, 28, 180, 43 }, true, "user_guidance", "User guidance", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 40, null },
                    { new byte[] { 31, 197, 128, 130, 146, 235, 143, 203, 80, 226, 185, 16, 151, 2, 31, 137 }, true, "not_reproducible", "Not reproducible", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 30, null },
                    { new byte[] { 160, 35, 139, 68, 189, 38, 120, 37, 146, 124, 104, 194, 231, 195, 250, 202 }, true, "solved_workaround", "Solved (workaround)", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 20, null },
                    { new byte[] { 231, 205, 177, 128, 103, 157, 83, 60, 94, 118, 250, 1, 150, 195, 42, 199 }, true, "solved_permanently", "Solved (permanent fix)", new byte[] { 184, 227, 71, 185, 137, 69, 208, 31, 189, 129, 180, 133, 151, 203, 225, 230 }, null, 10, null },
                    { new byte[] { 224, 10, 155, 7, 168, 215, 159, 107, 11, 106, 249, 66, 10, 188, 57, 185 }, true, "api", "Integration", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 70, null },
                    { new byte[] { 6, 158, 74, 23, 1, 168, 209, 29, 62, 196, 67, 48, 212, 182, 32, 207 }, true, "cancelled", "Cancelled", new byte[] { 171, 189, 83, 149, 50, 10, 147, 139, 133, 105, 110, 112, 208, 3, 192, 134 }, null, 60, null },
                    { new byte[] { 17, 93, 243, 98, 38, 140, 198, 0, 47, 90, 14, 220, 78, 253, 20, 29 }, true, "monitoring", "Monitoring", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 60, null },
                    { new byte[] { 158, 62, 207, 240, 208, 44, 82, 8, 178, 209, 73, 253, 4, 152, 173, 49 }, true, "application", "Application", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 10, null },
                    { new byte[] { 3, 7, 249, 33, 56, 201, 187, 115, 72, 226, 207, 104, 232, 214, 66, 161 }, true, "network", "Network", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 30, null },
                    { new byte[] { 63, 163, 142, 53, 174, 228, 134, 143, 150, 181, 152, 3, 109, 102, 145, 29 }, true, "unsuccessful", "Unsuccessful", new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, null, 30, null },
                    { new byte[] { 252, 250, 60, 58, 183, 159, 10, 16, 5, 156, 248, 148, 206, 71, 1, 227 }, true, "successful_with_issues", "Successful with issues", new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, null, 20, null },
                    { new byte[] { 127, 213, 45, 116, 107, 34, 211, 52, 46, 203, 36, 9, 167, 175, 90, 77 }, true, "successful", "Successful", new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, null, 10, null },
                    { new byte[] { 222, 221, 221, 1, 59, 100, 181, 38, 77, 4, 16, 0, 36, 178, 174, 52 }, true, "other", "Other", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 80, null },
                    { new byte[] { 83, 239, 99, 54, 202, 96, 154, 171, 122, 194, 66, 147, 48, 229, 241, 123 }, true, "policies", "Policies", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 70, null },
                    { new byte[] { 108, 67, 107, 21, 177, 151, 215, 119, 197, 236, 224, 67, 77, 143, 118, 21 }, true, "how_to", "How-to guides", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 60, null },
                    { new byte[] { 18, 168, 242, 221, 139, 137, 183, 155, 28, 220, 186, 206, 141, 39, 39, 156 }, true, "email", "Email and collaboration", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 50, null },
                    { new byte[] { 133, 189, 83, 92, 218, 137, 102, 155, 43, 223, 118, 58, 248, 22, 166, 241 }, true, "access", "Access and accounts", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 40, null },
                    { new byte[] { 131, 115, 52, 247, 186, 232, 40, 42, 249, 129, 234, 166, 17, 58, 114, 48 }, true, "network", "Network", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 30, null },
                    { new byte[] { 81, 153, 130, 243, 253, 243, 198, 149, 189, 152, 111, 224, 199, 157, 16, 85 }, true, "software", "Software", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 20, null },
                    { new byte[] { 131, 0, 64, 103, 180, 173, 63, 165, 75, 118, 37, 164, 62, 65, 29, 213 }, true, "hardware", "Hardware", new byte[] { 172, 100, 46, 70, 37, 189, 126, 44, 8, 86, 250, 96, 23, 10, 104, 57 }, null, 10, null },
                    { new byte[] { 201, 49, 46, 20, 186, 121, 253, 247, 215, 93, 153, 121, 50, 23, 155, 234 }, true, "emergency", "Emergency", new byte[] { 78, 135, 22, 205, 122, 150, 76, 248, 176, 62, 166, 255, 124, 44, 225, 142 }, null, 30, null },
                    { new byte[] { 70, 253, 45, 190, 174, 0, 213, 99, 249, 228, 120, 245, 26, 145, 66, 237 }, true, "normal", "Normal", new byte[] { 78, 135, 22, 205, 122, 150, 76, 248, 176, 62, 166, 255, 124, 44, 225, 142 }, null, 20, null },
                    { new byte[] { 232, 2, 14, 215, 167, 243, 72, 107, 91, 221, 61, 133, 63, 153, 182, 49 }, true, "standard", "Standard", new byte[] { 78, 135, 22, 205, 122, 150, 76, 248, 176, 62, 166, 255, 124, 44, 225, 142 }, null, 10, null },
                    { new byte[] { 197, 14, 133, 55, 5, 197, 225, 236, 240, 107, 123, 163, 16, 203, 94, 248 }, true, "other", "Other", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 60, null },
                    { new byte[] { 52, 177, 14, 199, 158, 58, 48, 21, 76, 197, 164, 160, 158, 106, 82, 113 }, true, "end_user", "End-user devices", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 50, null },
                    { new byte[] { 79, 74, 220, 67, 15, 52, 115, 34, 221, 196, 132, 196, 222, 242, 92, 213 }, true, "security", "Security", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 40, null },
                    { new byte[] { 121, 153, 5, 185, 20, 212, 210, 33, 66, 162, 154, 88, 191, 211, 103, 30 }, true, "infrastructure", "Infrastructure", new byte[] { 215, 116, 219, 148, 146, 151, 134, 184, 43, 195, 12, 243, 105, 159, 77, 12 }, null, 20, null },
                    { new byte[] { 103, 200, 62, 142, 83, 12, 192, 254, 233, 236, 137, 44, 246, 175, 92, 48 }, true, "backed_out", "Backed out", new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, null, 40, null },
                    { new byte[] { 39, 84, 128, 2, 47, 45, 57, 3, 222, 31, 224, 139, 66, 220, 120, 215 }, true, "walk_in", "Walk-in", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 50, null },
                    { new byte[] { 46, 173, 79, 133, 197, 37, 57, 123, 206, 77, 58, 81, 193, 41, 139, 93 }, true, "portal", "Portal", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 30, null },
                    { new byte[] { 136, 124, 230, 188, 132, 149, 170, 81, 125, 46, 144, 42, 242, 11, 181, 240 }, true, "permissions", "Permissions", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "access", 120, null },
                    { new byte[] { 77, 8, 184, 82, 211, 219, 243, 232, 240, 170, 71, 60, 122, 102, 82, 34 }, true, "password", "Password or sign-in", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "access", 110, null },
                    { new byte[] { 111, 183, 210, 219, 57, 234, 187, 198, 174, 177, 167, 126, 244, 232, 178, 67 }, true, "wifi", "Wi-Fi", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "network", 100, null },
                    { new byte[] { 24, 168, 55, 77, 24, 107, 249, 187, 131, 104, 112, 54, 250, 48, 149, 126 }, true, "vpn", "VPN", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "network", 90, null },
                    { new byte[] { 9, 96, 136, 239, 8, 238, 227, 12, 185, 120, 7, 144, 88, 176, 24, 228 }, true, "connectivity", "Connectivity", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "network", 80, null },
                    { new byte[] { 18, 46, 80, 164, 205, 232, 141, 110, 15, 81, 37, 149, 240, 150, 89, 218 }, true, "performance", "Performance", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "software", 70, null },
                    { new byte[] { 131, 153, 138, 137, 253, 149, 121, 167, 230, 232, 185, 124, 161, 140, 73, 126 }, true, "installation", "Installation", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "software", 60, null },
                    { new byte[] { 8, 75, 83, 61, 208, 146, 178, 94, 143, 212, 185, 141, 202, 229, 241, 44 }, true, "application_error", "Application error", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "software", 50, null },
                    { new byte[] { 57, 52, 40, 123, 250, 144, 184, 179, 148, 26, 111, 79, 20, 121, 169, 108 }, true, "peripheral", "Peripheral", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "hardware", 40, null },
                    { new byte[] { 18, 10, 89, 0, 208, 213, 183, 193, 209, 199, 210, 192, 165, 160, 103, 219 }, true, "printer", "Printer", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "hardware", 30, null },
                    { new byte[] { 102, 92, 110, 239, 251, 29, 132, 203, 254, 24, 94, 131, 151, 146, 116, 81 }, true, "desktop", "Desktop", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "hardware", 20, null },
                    { new byte[] { 144, 242, 115, 111, 21, 24, 71, 254, 100, 9, 45, 85, 109, 71, 28, 71 }, true, "laptop", "Laptop", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "hardware", 10, null },
                    { new byte[] { 149, 170, 8, 226, 249, 80, 105, 197, 200, 0, 154, 154, 98, 13, 176, 92 }, true, "other", "Other", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 60, null },
                    { new byte[] { 58, 32, 1, 229, 203, 222, 120, 47, 96, 209, 197, 162, 251, 30, 4, 57 }, true, "email", "Email and collaboration", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 50, null },
                    { new byte[] { 57, 181, 51, 165, 210, 31, 40, 24, 58, 89, 94, 76, 43, 27, 200, 72 }, true, "access", "Access and accounts", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 40, null },
                    { new byte[] { 183, 86, 77, 100, 15, 165, 254, 70, 69, 91, 53, 12, 238, 248, 227, 242 }, true, "network", "Network", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 30, null },
                    { new byte[] { 138, 107, 99, 201, 45, 241, 4, 6, 153, 188, 41, 111, 85, 166, 33, 169 }, true, "software", "Software", new byte[] { 143, 81, 87, 165, 49, 201, 140, 184, 110, 123, 192, 184, 249, 61, 42, 45 }, null, 20, null },
                    { new byte[] { 115, 95, 206, 25, 248, 184, 85, 35, 69, 221, 64, 56, 48, 119, 80, 38 }, true, "locked_account", "Locked account", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "access", 130, null },
                    { new byte[] { 226, 39, 74, 61, 155, 165, 24, 223, 180, 62, 239, 228, 64, 136, 232, 247 }, true, "chat", "Chat", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 40, null },
                    { new byte[] { 219, 55, 106, 220, 6, 12, 124, 118, 17, 145, 138, 171, 0, 172, 178, 177 }, true, "mail_delivery", "Mail delivery", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "email", 140, null },
                    { new byte[] { 45, 55, 14, 126, 104, 220, 165, 203, 112, 241, 191, 93, 137, 245, 122, 152 }, true, "meetings", "Meetings and calls", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "email", 160, null },
                    { new byte[] { 120, 119, 222, 186, 156, 56, 216, 72, 216, 192, 57, 217, 154, 244, 196, 240 }, true, "email", "Email", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 20, null },
                    { new byte[] { 177, 95, 185, 63, 131, 155, 46, 187, 189, 176, 215, 78, 112, 65, 35, 158 }, true, "phone", "Phone", new byte[] { 234, 34, 190, 48, 172, 206, 105, 200, 91, 13, 94, 88, 240, 218, 156, 152 }, null, 10, null },
                    { new byte[] { 94, 138, 9, 75, 233, 51, 75, 108, 227, 75, 159, 39, 59, 13, 58, 210 }, true, "report", "Report", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "information", 100, null },
                    { new byte[] { 56, 207, 227, 97, 187, 49, 160, 2, 190, 127, 233, 154, 102, 126, 12, 232 }, true, "question", "Question", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "information", 90, null },
                    { new byte[] { 185, 223, 154, 13, 201, 248, 83, 152, 182, 243, 137, 155, 66, 123, 57, 67 }, true, "license", "License", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "software", 80, null },
                    { new byte[] { 192, 102, 158, 39, 88, 26, 245, 247, 60, 234, 29, 117, 89, 61, 217, 213 }, true, "install_software", "Install software", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "software", 70, null },
                    { new byte[] { 201, 160, 34, 196, 118, 152, 158, 52, 94, 230, 210, 126, 137, 177, 240, 59 }, true, "accessory", "Accessory", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "hardware", 60, null },
                    { new byte[] { 176, 27, 155, 207, 171, 214, 228, 42, 157, 9, 64, 70, 144, 160, 73, 117 }, true, "replacement", "Replacement", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "hardware", 50, null },
                    { new byte[] { 254, 173, 139, 212, 14, 248, 96, 143, 190, 83, 19, 13, 255, 212, 149, 135 }, true, "new_device", "New device", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "hardware", 40, null },
                    { new byte[] { 234, 249, 223, 11, 190, 114, 106, 40, 169, 240, 189, 73, 254, 135, 208, 166 }, true, "remove_access", "Remove access", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "access", 30, null },
                    { new byte[] { 21, 207, 96, 205, 146, 28, 199, 71, 82, 147, 251, 197, 201, 139, 55, 162 }, true, "permission_change", "Permission change", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "access", 20, null },
                    { new byte[] { 37, 158, 124, 209, 159, 50, 73, 221, 121, 196, 185, 172, 186, 141, 47, 167 }, true, "new_account", "New account", new byte[] { 40, 82, 253, 173, 60, 82, 168, 148, 193, 154, 73, 124, 7, 245, 63, 115 }, "access", 10, null },
                    { new byte[] { 166, 208, 89, 197, 99, 176, 179, 37, 41, 241, 153, 8, 235, 132, 92, 255 }, true, "other", "Other", new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, null, 50, null },
                    { new byte[] { 233, 16, 111, 139, 62, 80, 34, 134, 27, 2, 25, 10, 132, 8, 30, 50 }, true, "information", "Information", new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, null, 40, null },
                    { new byte[] { 243, 118, 42, 173, 249, 17, 43, 64, 206, 214, 99, 57, 241, 37, 86, 111 }, true, "software", "Software", new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, null, 30, null },
                    { new byte[] { 15, 52, 62, 70, 143, 254, 38, 127, 94, 5, 103, 161, 80, 56, 224, 150 }, true, "hardware", "Hardware", new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, null, 20, null },
                    { new byte[] { 149, 128, 125, 251, 249, 41, 110, 138, 84, 85, 93, 214, 155, 124, 224, 80 }, true, "access", "Access", new byte[] { 20, 147, 117, 248, 170, 234, 112, 157, 112, 121, 205, 146, 36, 195, 123, 132 }, null, 10, null },
                    { new byte[] { 201, 78, 181, 233, 118, 157, 31, 156, 76, 41, 93, 30, 16, 62, 5, 141 }, true, "mailbox", "Mailbox", new byte[] { 0, 230, 249, 123, 89, 8, 252, 198, 189, 118, 255, 199, 238, 224, 34, 254 }, "email", 150, null },
                    { new byte[] { 18, 236, 189, 32, 213, 253, 220, 159, 165, 26, 10, 233, 41, 177, 240, 231 }, true, "cancelled", "Cancelled", new byte[] { 239, 57, 87, 211, 214, 19, 118, 177, 95, 206, 60, 51, 97, 93, 10, 13 }, null, 50, null }
                });

            migrationBuilder.CreateIndex(
                name: "ix_fields_type_key_key",
                schema: "metadata",
                table: "fields",
                columns: new[] { "type_key", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lifecycles_type_key",
                schema: "metadata",
                table: "lifecycles",
                column: "type_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rules_type_key_rule_key",
                schema: "metadata",
                table: "rules",
                columns: new[] { "type_key", "rule_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_types_key",
                schema: "metadata",
                table: "types",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_types_parent_key",
                schema: "metadata",
                table: "types",
                column: "parent_key");

            migrationBuilder.CreateIndex(
                name: "ix_value_list_items_list_id_key",
                schema: "metadata",
                table: "value_list_items",
                columns: new[] { "list_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_value_lists_key",
                schema: "metadata",
                table: "value_lists",
                column: "key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fields",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "lifecycles",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "types",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "value_list_items",
                schema: "metadata");

            migrationBuilder.DropTable(
                name: "value_lists",
                schema: "metadata");
        }
    }
}
