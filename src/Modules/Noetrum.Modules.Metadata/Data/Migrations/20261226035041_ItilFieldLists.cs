using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class ItilFieldLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "parent_key",
                schema: "metadata",
                table: "value_list_items",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_lists",
                columns: new[] { "id", "description", "key", "name" },
                values: new object[,]
                {
                    { new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "Subcategories of incidents, each under a category.", "incident_subcategory", "Incident subcategories" },
                    { new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), "Categories of service requests.", "request_category", "Request categories" },
                    { new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "Subcategories of service requests, each under a category.", "request_subcategory", "Request subcategories" },
                    { new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), "How a service request was completed.", "request_fulfilment_code", "Request fulfilment codes" },
                    { new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), "Categories of incidents.", "incident_category", "Incident categories" },
                    { new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), "How an incident was resolved.", "incident_resolution_code", "Incident resolution codes" },
                    { new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), "How a work item was raised.", "work_item_channel", "Channels" }
                });

            migrationBuilder.InsertData(
                schema: "metadata",
                table: "value_list_items",
                columns: new[] { "id", "is_active", "key", "label", "list_id", "parent_key", "sort_order", "state_category" },
                values: new object[,]
                {
                    { new Guid("084b533d-d092-b25e-8fd4-b98dcae5f12c"), true, "application_error", "Application error", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "software", 50, null },
                    { new Guid("096088ef-08ee-e30c-b978-079058b018e4"), true, "connectivity", "Connectivity", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "network", 80, null },
                    { new Guid("0f343e46-8ffe-267f-5e05-67a15038e096"), true, "hardware", "Hardware", new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), null, 20, null },
                    { new Guid("115df362-268c-c600-2f5a-0edc4efd141d"), true, "monitoring", "Monitoring", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 60, null },
                    { new Guid("120a5900-d0d5-b7c1-d1c7-d2c0a5a067db"), true, "printer", "Printer", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "hardware", 30, null },
                    { new Guid("122e50a4-cde8-8d6e-0f51-2595f09659da"), true, "performance", "Performance", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "software", 70, null },
                    { new Guid("15cf60cd-921c-c747-5293-fbc5c98b37a2"), true, "permission_change", "Permission change", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "access", 20, null },
                    { new Guid("18a8374d-186b-f9bb-8368-7036fa30957e"), true, "vpn", "VPN", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "network", 90, null },
                    { new Guid("1f0bcede-ef02-a9c6-eeed-01fbfadd047d"), true, "cancelled", "Cancelled", new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), null, 50, null },
                    { new Guid("1fc58082-92eb-8fcb-50e2-b91097021f89"), true, "not_reproducible", "Not reproducible", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 30, null },
                    { new Guid("259e7cd1-9f32-49dd-79c4-b9acba8d2fa7"), true, "new_account", "New account", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "access", 10, null },
                    { new Guid("27548002-2f2d-3903-de1f-e08b42dc78d7"), true, "walk_in", "Walk-in", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 50, null },
                    { new Guid("2d370e7e-68dc-a5cb-70f1-bf5d89f57a98"), true, "meetings", "Meetings and calls", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "email", 160, null },
                    { new Guid("2ead4f85-c525-397b-ce4d-3a51c1298b5d"), true, "portal", "Portal", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 30, null },
                    { new Guid("38cfe361-bb31-a002-be7f-e99a667e0ce8"), true, "question", "Question", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "information", 90, null },
                    { new Guid("3934287b-fa90-b8b3-941a-6f4f1479a96c"), true, "peripheral", "Peripheral", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "hardware", 40, null },
                    { new Guid("39b533a5-d21f-2818-3a59-5e4c2b1bc848"), true, "access", "Access and accounts", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 40, null },
                    { new Guid("3a2001e5-cbde-782f-60d1-c5a2fb1e0439"), true, "email", "Email and collaboration", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 50, null },
                    { new Guid("3ec2610a-2e7f-75a7-80a7-e9bae62c446f"), true, "rejected", "Rejected", new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), null, 30, null },
                    { new Guid("4d08b852-d3db-f3e8-f0aa-473c7a665222"), true, "password", "Password or sign-in", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "access", 110, null },
                    { new Guid("5e8a094b-e933-4b6c-e34b-9f273b0d3ad2"), true, "report", "Report", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "information", 100, null },
                    { new Guid("665c6eef-fb1d-84cb-fe18-5e8397927451"), true, "desktop", "Desktop", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "hardware", 20, null },
                    { new Guid("6fb7d2db-39ea-bbc6-aeb1-a77ef4e8b243"), true, "wifi", "Wi-Fi", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "network", 100, null },
                    { new Guid("735fce19-f8b8-5523-45dd-403830775026"), true, "locked_account", "Locked account", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "access", 130, null },
                    { new Guid("7877deba-9c38-d848-d8c0-39d99af4c4f0"), true, "email", "Email", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 20, null },
                    { new Guid("83998a89-fd95-79a7-e6e8-b97ca18c497e"), true, "installation", "Installation", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "software", 60, null },
                    { new Guid("887ce6bc-8495-aa51-7d2e-902af20bb5f0"), true, "permissions", "Permissions", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "access", 120, null },
                    { new Guid("8a6b63c9-2df1-0406-99bc-296f55a621a9"), true, "software", "Software", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 20, null },
                    { new Guid("8b71e992-771b-c674-0f22-3b28c6dcd8df"), true, "duplicate", "Duplicate", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 50, null },
                    { new Guid("90f2736f-1518-47fe-6409-2d556d471c47"), true, "laptop", "Laptop", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "hardware", 10, null },
                    { new Guid("95807dfb-f929-6e8a-5455-5dd69b7ce050"), true, "access", "Access", new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), null, 10, null },
                    { new Guid("95aa08e2-f950-69c5-c800-9a9a620db05c"), true, "other", "Other", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 60, null },
                    { new Guid("97eedfa5-795a-b0f8-b4b7-09405b1cb42b"), true, "user_guidance", "User guidance", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 40, null },
                    { new Guid("a0238b44-bd26-7825-927c-68c2e7c3faca"), true, "solved_workaround", "Solved (workaround)", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 20, null },
                    { new Guid("a6d059c5-63b0-b325-29f1-9908eb845cff"), true, "other", "Other", new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), null, 50, null },
                    { new Guid("b01b9bcf-abd6-e42a-9d09-404690a04975"), true, "replacement", "Replacement", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "hardware", 50, null },
                    { new Guid("b15fb93f-839b-2ebb-bdb0-d74e7041239e"), true, "phone", "Phone", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 10, null },
                    { new Guid("b7564d64-0fa5-fe46-455b-350ceef8e3f2"), true, "network", "Network", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 30, null },
                    { new Guid("b9df9a0d-c9f8-5398-b6f3-899b427b3943"), true, "license", "License", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "software", 80, null },
                    { new Guid("c0669e27-581a-f5f7-3cea-1d75593dd9d5"), true, "install_software", "Install software", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "software", 70, null },
                    { new Guid("c94eb5e9-769d-1f9c-4c29-5d1e103e058d"), true, "mailbox", "Mailbox", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "email", 150, null },
                    { new Guid("c9a022c4-7698-9e34-5ee6-d27e89b1f03b"), true, "accessory", "Accessory", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "hardware", 60, null },
                    { new Guid("d0ab2894-daee-4545-5552-6357711b61e3"), true, "cancelled", "Cancelled", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 60, null },
                    { new Guid("daee40ce-2c9e-1867-798b-40e7d37dc679"), true, "hardware", "Hardware", new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"), null, 10, null },
                    { new Guid("db376adc-060c-7c76-1191-8aab00acb2b1"), true, "mail_delivery", "Mail delivery", new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"), "email", 140, null },
                    { new Guid("dd88cd35-7007-7295-1b0b-6b7dbd8b13d8"), true, "fulfilled", "Fulfilled", new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), null, 10, null },
                    { new Guid("de7e1eb2-7809-7740-7d82-93c3a627fb2f"), true, "partially_fulfilled", "Partially fulfilled", new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), null, 20, null },
                    { new Guid("e00a9b07-a8d7-9f6b-0b6a-f9420abc39b9"), true, "api", "Integration", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 70, null },
                    { new Guid("e2274a3d-9ba5-18df-b43e-efe44088e8f7"), true, "chat", "Chat", new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"), null, 40, null },
                    { new Guid("e497464d-4744-5faa-d7c5-7d0d5a8849c5"), true, "duplicate", "Duplicate", new Guid("7e684f22-6803-d610-5514-b1815456ffcf"), null, 40, null },
                    { new Guid("e7cdb180-679d-533c-5e76-fa0196c32ac7"), true, "solved_permanently", "Solved (permanent fix)", new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"), null, 10, null },
                    { new Guid("e9106f8b-3e50-2286-1b02-190a84081e32"), true, "information", "Information", new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), null, 40, null },
                    { new Guid("eaf9df0b-be72-6a28-a9f0-bd49fe87d0a6"), true, "remove_access", "Remove access", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "access", 30, null },
                    { new Guid("f3762aad-f911-2b40-ced6-6339f125566f"), true, "software", "Software", new Guid("149375f8-aaea-709d-7079-cd9224c37b84"), null, 30, null },
                    { new Guid("fead8bd4-0ef8-608f-be53-130dffd49587"), true, "new_device", "New device", new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"), "hardware", 40, null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("084b533d-d092-b25e-8fd4-b98dcae5f12c"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("096088ef-08ee-e30c-b978-079058b018e4"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("0f343e46-8ffe-267f-5e05-67a15038e096"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("115df362-268c-c600-2f5a-0edc4efd141d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("120a5900-d0d5-b7c1-d1c7-d2c0a5a067db"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("122e50a4-cde8-8d6e-0f51-2595f09659da"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("15cf60cd-921c-c747-5293-fbc5c98b37a2"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("18a8374d-186b-f9bb-8368-7036fa30957e"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("1f0bcede-ef02-a9c6-eeed-01fbfadd047d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("1fc58082-92eb-8fcb-50e2-b91097021f89"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("259e7cd1-9f32-49dd-79c4-b9acba8d2fa7"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("27548002-2f2d-3903-de1f-e08b42dc78d7"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("2d370e7e-68dc-a5cb-70f1-bf5d89f57a98"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("2ead4f85-c525-397b-ce4d-3a51c1298b5d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("38cfe361-bb31-a002-be7f-e99a667e0ce8"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3934287b-fa90-b8b3-941a-6f4f1479a96c"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("39b533a5-d21f-2818-3a59-5e4c2b1bc848"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3a2001e5-cbde-782f-60d1-c5a2fb1e0439"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3ec2610a-2e7f-75a7-80a7-e9bae62c446f"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4d08b852-d3db-f3e8-f0aa-473c7a665222"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("5e8a094b-e933-4b6c-e34b-9f273b0d3ad2"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("665c6eef-fb1d-84cb-fe18-5e8397927451"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("6fb7d2db-39ea-bbc6-aeb1-a77ef4e8b243"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("735fce19-f8b8-5523-45dd-403830775026"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("7877deba-9c38-d848-d8c0-39d99af4c4f0"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("83998a89-fd95-79a7-e6e8-b97ca18c497e"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("887ce6bc-8495-aa51-7d2e-902af20bb5f0"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("8a6b63c9-2df1-0406-99bc-296f55a621a9"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("8b71e992-771b-c674-0f22-3b28c6dcd8df"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("90f2736f-1518-47fe-6409-2d556d471c47"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("95807dfb-f929-6e8a-5455-5dd69b7ce050"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("95aa08e2-f950-69c5-c800-9a9a620db05c"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("97eedfa5-795a-b0f8-b4b7-09405b1cb42b"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("a0238b44-bd26-7825-927c-68c2e7c3faca"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("a6d059c5-63b0-b325-29f1-9908eb845cff"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b01b9bcf-abd6-e42a-9d09-404690a04975"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b15fb93f-839b-2ebb-bdb0-d74e7041239e"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b7564d64-0fa5-fe46-455b-350ceef8e3f2"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b9df9a0d-c9f8-5398-b6f3-899b427b3943"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c0669e27-581a-f5f7-3cea-1d75593dd9d5"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c94eb5e9-769d-1f9c-4c29-5d1e103e058d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c9a022c4-7698-9e34-5ee6-d27e89b1f03b"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("d0ab2894-daee-4545-5552-6357711b61e3"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("daee40ce-2c9e-1867-798b-40e7d37dc679"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("db376adc-060c-7c76-1191-8aab00acb2b1"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("dd88cd35-7007-7295-1b0b-6b7dbd8b13d8"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("de7e1eb2-7809-7740-7d82-93c3a627fb2f"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e00a9b07-a8d7-9f6b-0b6a-f9420abc39b9"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e2274a3d-9ba5-18df-b43e-efe44088e8f7"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e497464d-4744-5faa-d7c5-7d0d5a8849c5"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e7cdb180-679d-533c-5e76-fa0196c32ac7"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e9106f8b-3e50-2286-1b02-190a84081e32"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("eaf9df0b-be72-6a28-a9f0-bd49fe87d0a6"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("f3762aad-f911-2b40-ced6-6339f125566f"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fead8bd4-0ef8-608f-be53-130dffd49587"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("00e6f97b-5908-fcc6-bd76-ffc7eee022fe"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("149375f8-aaea-709d-7079-cd9224c37b84"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("2852fdad-3c52-a894-c19a-497c07f53f73"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("7e684f22-6803-d610-5514-b1815456ffcf"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("8f5157a5-31c9-8cb8-6e7b-c0b8f93d2a2d"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("b8e347b9-8945-d01f-bd81-b48597cbe1e6"));

            migrationBuilder.DeleteData(
                schema: "metadata",
                table: "value_lists",
                keyColumn: "id",
                keyValue: new Guid("ea22be30-acce-69c8-5b0d-5e58f0da9c98"));

            migrationBuilder.DropColumn(
                name: "parent_key",
                schema: "metadata",
                table: "value_list_items");
        }
    }
}
