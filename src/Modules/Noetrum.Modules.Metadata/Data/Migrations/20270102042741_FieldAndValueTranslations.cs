using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Modules.Metadata.Data.Migrations
{
    /// <inheritdoc />
    public partial class FieldAndValueTranslations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "translations",
                schema: "metadata",
                table: "value_list_items",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "translations",
                schema: "metadata",
                table: "fields",
                type: "jsonb",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("0307f921-38c9-bb73-48e2-cf68e8d642a1"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("069e4a17-01a8-d11d-3ec4-4330d4b620cf"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("084b533d-d092-b25e-8fd4-b98dcae5f12c"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("096088ef-08ee-e30c-b978-079058b018e4"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("0f343e46-8ffe-267f-5e05-67a15038e096"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("115df362-268c-c600-2f5a-0edc4efd141d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("120a5900-d0d5-b7c1-d1c7-d2c0a5a067db"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("122e50a4-cde8-8d6e-0f51-2595f09659da"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("12a8f2dd-8b89-b79b-1cdc-bace8d27279c"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("12ecbd20-d5fd-dc9f-a51a-0ae929b1f0e7"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("15cf60cd-921c-c747-5293-fbc5c98b37a2"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("189bd1bb-d849-0864-2da4-a2ce8255eeb3"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("18a8374d-186b-f9bb-8368-7036fa30957e"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("1f0bcede-ef02-a9c6-eeed-01fbfadd047d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("1fc58082-92eb-8fcb-50e2-b91097021f89"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("259e7cd1-9f32-49dd-79c4-b9acba8d2fa7"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("27548002-2f2d-3903-de1f-e08b42dc78d7"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("2d370e7e-68dc-a5cb-70f1-bf5d89f57a98"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("2ead4f85-c525-397b-ce4d-3a51c1298b5d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("34b10ec7-9e3a-3015-4cc5-a4a09e6a5271"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("38cfe361-bb31-a002-be7f-e99a667e0ce8"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3934287b-fa90-b8b3-941a-6f4f1479a96c"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("39b533a5-d21f-2818-3a59-5e4c2b1bc848"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3a2001e5-cbde-782f-60d1-c5a2fb1e0439"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3ec2610a-2e7f-75a7-80a7-e9bae62c446f"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("3fa38e35-aee4-868f-96b5-98036d66911d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("46fd2dbe-ae00-d563-f9e4-78f51a9142ed"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4837df37-4ca2-b9b1-8b42-27e4edd5dcd3"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4d08b852-d3db-f3e8-f0aa-473c7a665222"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("4f4adc43-0f34-7322-ddc4-84c4def25cd5"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("519982f3-fdf3-c695-bd98-6fe0c79d1055"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("53ef6336-ca60-9aab-7ac2-429330e5f17b"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("5e8a094b-e933-4b6c-e34b-9f273b0d3ad2"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("665c6eef-fb1d-84cb-fe18-5e8397927451"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("67c83e8e-530c-c0fe-e9ec-892cf6af5c30"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("6c436b15-b197-d777-c5ec-e0434d8f7615"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("6fb7d2db-39ea-bbc6-aeb1-a77ef4e8b243"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("735fce19-f8b8-5523-45dd-403830775026"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("7877deba-9c38-d848-d8c0-39d99af4c4f0"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("799905b9-14d4-d221-42a2-9a58bfd3671e"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("7fd52d74-6b22-d334-2ecb-2409a7af5a4d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("83004067-b4ad-3fa5-4b76-25a43e411dd5"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("837334f7-bae8-282a-f981-eaa6113a7230"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("83998a89-fd95-79a7-e6e8-b97ca18c497e"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("85bd535c-da89-669b-2bdf-763af816a6f1"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("887ce6bc-8495-aa51-7d2e-902af20bb5f0"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("8a6b63c9-2df1-0406-99bc-296f55a621a9"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("8b71e992-771b-c674-0f22-3b28c6dcd8df"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("90f2736f-1518-47fe-6409-2d556d471c47"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("95807dfb-f929-6e8a-5455-5dd69b7ce050"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("95aa08e2-f950-69c5-c800-9a9a620db05c"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("97eedfa5-795a-b0f8-b4b7-09405b1cb42b"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("9e3ecff0-d02c-5208-b2d1-49fd0498ad31"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("a0238b44-bd26-7825-927c-68c2e7c3faca"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("a6d059c5-63b0-b325-29f1-9908eb845cff"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("ad6c55a5-ec58-6b83-0ac2-77bd049f45d3"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b01b9bcf-abd6-e42a-9d09-404690a04975"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b15fb93f-839b-2ebb-bdb0-d74e7041239e"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b7564d64-0fa5-fe46-455b-350ceef8e3f2"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("b9df9a0d-c9f8-5398-b6f3-899b427b3943"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c0669e27-581a-f5f7-3cea-1d75593dd9d5"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c50e8537-05c5-e1ec-f06b-7ba310cb5ef8"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c9312e14-ba79-fdf7-d75d-997932179bea"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c94eb5e9-769d-1f9c-4c29-5d1e103e058d"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("c9a022c4-7698-9e34-5ee6-d27e89b1f03b"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("d0ab2894-daee-4545-5552-6357711b61e3"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("daee40ce-2c9e-1867-798b-40e7d37dc679"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("db376adc-060c-7c76-1191-8aab00acb2b1"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("dd88cd35-7007-7295-1b0b-6b7dbd8b13d8"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("de7e1eb2-7809-7740-7d82-93c3a627fb2f"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("dedddd01-3b64-b526-4d04-100024b2ae34"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e00a9b07-a8d7-9f6b-0b6a-f9420abc39b9"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e2274a3d-9ba5-18df-b43e-efe44088e8f7"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e497464d-4744-5faa-d7c5-7d0d5a8849c5"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e7cdb180-679d-533c-5e76-fa0196c32ac7"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e8020ed7-a7f3-486b-5bdd-3d853f99b631"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("e9106f8b-3e50-2286-1b02-190a84081e32"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("ea22068d-8999-e953-e0d7-bd3b43e24d8b"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("eaf9df0b-be72-6a28-a9f0-bd49fe87d0a6"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("f3762aad-f911-2b40-ced6-6339f125566f"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fcfa3c3a-b79f-0a10-059c-f894ce4701e3"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fd43126f-171d-a700-9864-d5b7d59cd1d2"),
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new Guid("fead8bd4-0ef8-608f-be53-130dffd49587"),
                column: "translations",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "translations",
                schema: "metadata",
                table: "value_list_items");

            migrationBuilder.DropColumn(
                name: "translations",
                schema: "metadata",
                table: "fields");
        }
    }
}
