using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Metadata.Migrations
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
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "translations",
                schema: "metadata",
                table: "fields",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 218, 238, 64, 206, 44, 158, 24, 103, 121, 139, 64, 231, 211, 125, 198, 121 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 72, 55, 223, 55, 76, 162, 185, 177, 139, 66, 39, 228, 237, 213, 220, 211 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 173, 108, 85, 165, 236, 88, 107, 131, 10, 194, 119, 189, 4, 159, 69, 211 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 24, 155, 209, 187, 216, 73, 8, 100, 45, 164, 162, 206, 130, 85, 238, 179 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 253, 67, 18, 111, 23, 29, 167, 0, 152, 100, 213, 183, 213, 156, 209, 210 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 234, 34, 6, 141, 137, 153, 233, 83, 224, 215, 189, 59, 67, 226, 77, 139 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 31, 11, 206, 222, 239, 2, 169, 198, 238, 237, 1, 251, 250, 221, 4, 125 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 228, 151, 70, 77, 71, 68, 95, 170, 215, 197, 125, 13, 90, 136, 73, 197 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 62, 194, 97, 10, 46, 127, 117, 167, 128, 167, 233, 186, 230, 44, 68, 111 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 222, 126, 30, 178, 120, 9, 119, 64, 125, 130, 147, 195, 166, 39, 251, 47 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 221, 136, 205, 53, 112, 7, 114, 149, 27, 11, 107, 125, 189, 139, 19, 216 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 208, 171, 40, 148, 218, 238, 69, 69, 85, 82, 99, 87, 113, 27, 97, 227 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 139, 113, 233, 146, 119, 27, 198, 116, 15, 34, 59, 40, 198, 220, 216, 223 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 151, 238, 223, 165, 121, 90, 176, 248, 180, 183, 9, 64, 91, 28, 180, 43 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 31, 197, 128, 130, 146, 235, 143, 203, 80, 226, 185, 16, 151, 2, 31, 137 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 160, 35, 139, 68, 189, 38, 120, 37, 146, 124, 104, 194, 231, 195, 250, 202 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 231, 205, 177, 128, 103, 157, 83, 60, 94, 118, 250, 1, 150, 195, 42, 199 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 224, 10, 155, 7, 168, 215, 159, 107, 11, 106, 249, 66, 10, 188, 57, 185 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 6, 158, 74, 23, 1, 168, 209, 29, 62, 196, 67, 48, 212, 182, 32, 207 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 17, 93, 243, 98, 38, 140, 198, 0, 47, 90, 14, 220, 78, 253, 20, 29 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 158, 62, 207, 240, 208, 44, 82, 8, 178, 209, 73, 253, 4, 152, 173, 49 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 3, 7, 249, 33, 56, 201, 187, 115, 72, 226, 207, 104, 232, 214, 66, 161 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 63, 163, 142, 53, 174, 228, 134, 143, 150, 181, 152, 3, 109, 102, 145, 29 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 252, 250, 60, 58, 183, 159, 10, 16, 5, 156, 248, 148, 206, 71, 1, 227 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 127, 213, 45, 116, 107, 34, 211, 52, 46, 203, 36, 9, 167, 175, 90, 77 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 222, 221, 221, 1, 59, 100, 181, 38, 77, 4, 16, 0, 36, 178, 174, 52 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 83, 239, 99, 54, 202, 96, 154, 171, 122, 194, 66, 147, 48, 229, 241, 123 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 108, 67, 107, 21, 177, 151, 215, 119, 197, 236, 224, 67, 77, 143, 118, 21 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 18, 168, 242, 221, 139, 137, 183, 155, 28, 220, 186, 206, 141, 39, 39, 156 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 133, 189, 83, 92, 218, 137, 102, 155, 43, 223, 118, 58, 248, 22, 166, 241 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 131, 115, 52, 247, 186, 232, 40, 42, 249, 129, 234, 166, 17, 58, 114, 48 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 81, 153, 130, 243, 253, 243, 198, 149, 189, 152, 111, 224, 199, 157, 16, 85 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 131, 0, 64, 103, 180, 173, 63, 165, 75, 118, 37, 164, 62, 65, 29, 213 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 201, 49, 46, 20, 186, 121, 253, 247, 215, 93, 153, 121, 50, 23, 155, 234 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 70, 253, 45, 190, 174, 0, 213, 99, 249, 228, 120, 245, 26, 145, 66, 237 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 232, 2, 14, 215, 167, 243, 72, 107, 91, 221, 61, 133, 63, 153, 182, 49 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 197, 14, 133, 55, 5, 197, 225, 236, 240, 107, 123, 163, 16, 203, 94, 248 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 52, 177, 14, 199, 158, 58, 48, 21, 76, 197, 164, 160, 158, 106, 82, 113 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 79, 74, 220, 67, 15, 52, 115, 34, 221, 196, 132, 196, 222, 242, 92, 213 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 121, 153, 5, 185, 20, 212, 210, 33, 66, 162, 154, 88, 191, 211, 103, 30 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 103, 200, 62, 142, 83, 12, 192, 254, 233, 236, 137, 44, 246, 175, 92, 48 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 39, 84, 128, 2, 47, 45, 57, 3, 222, 31, 224, 139, 66, 220, 120, 215 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 46, 173, 79, 133, 197, 37, 57, 123, 206, 77, 58, 81, 193, 41, 139, 93 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 136, 124, 230, 188, 132, 149, 170, 81, 125, 46, 144, 42, 242, 11, 181, 240 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 77, 8, 184, 82, 211, 219, 243, 232, 240, 170, 71, 60, 122, 102, 82, 34 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 111, 183, 210, 219, 57, 234, 187, 198, 174, 177, 167, 126, 244, 232, 178, 67 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 24, 168, 55, 77, 24, 107, 249, 187, 131, 104, 112, 54, 250, 48, 149, 126 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 9, 96, 136, 239, 8, 238, 227, 12, 185, 120, 7, 144, 88, 176, 24, 228 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 18, 46, 80, 164, 205, 232, 141, 110, 15, 81, 37, 149, 240, 150, 89, 218 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 131, 153, 138, 137, 253, 149, 121, 167, 230, 232, 185, 124, 161, 140, 73, 126 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 8, 75, 83, 61, 208, 146, 178, 94, 143, 212, 185, 141, 202, 229, 241, 44 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 57, 52, 40, 123, 250, 144, 184, 179, 148, 26, 111, 79, 20, 121, 169, 108 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 18, 10, 89, 0, 208, 213, 183, 193, 209, 199, 210, 192, 165, 160, 103, 219 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 102, 92, 110, 239, 251, 29, 132, 203, 254, 24, 94, 131, 151, 146, 116, 81 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 144, 242, 115, 111, 21, 24, 71, 254, 100, 9, 45, 85, 109, 71, 28, 71 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 149, 170, 8, 226, 249, 80, 105, 197, 200, 0, 154, 154, 98, 13, 176, 92 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 58, 32, 1, 229, 203, 222, 120, 47, 96, 209, 197, 162, 251, 30, 4, 57 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 57, 181, 51, 165, 210, 31, 40, 24, 58, 89, 94, 76, 43, 27, 200, 72 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 183, 86, 77, 100, 15, 165, 254, 70, 69, 91, 53, 12, 238, 248, 227, 242 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 138, 107, 99, 201, 45, 241, 4, 6, 153, 188, 41, 111, 85, 166, 33, 169 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 115, 95, 206, 25, 248, 184, 85, 35, 69, 221, 64, 56, 48, 119, 80, 38 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 226, 39, 74, 61, 155, 165, 24, 223, 180, 62, 239, 228, 64, 136, 232, 247 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 219, 55, 106, 220, 6, 12, 124, 118, 17, 145, 138, 171, 0, 172, 178, 177 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 45, 55, 14, 126, 104, 220, 165, 203, 112, 241, 191, 93, 137, 245, 122, 152 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 120, 119, 222, 186, 156, 56, 216, 72, 216, 192, 57, 217, 154, 244, 196, 240 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 177, 95, 185, 63, 131, 155, 46, 187, 189, 176, 215, 78, 112, 65, 35, 158 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 94, 138, 9, 75, 233, 51, 75, 108, 227, 75, 159, 39, 59, 13, 58, 210 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 56, 207, 227, 97, 187, 49, 160, 2, 190, 127, 233, 154, 102, 126, 12, 232 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 185, 223, 154, 13, 201, 248, 83, 152, 182, 243, 137, 155, 66, 123, 57, 67 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 192, 102, 158, 39, 88, 26, 245, 247, 60, 234, 29, 117, 89, 61, 217, 213 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 201, 160, 34, 196, 118, 152, 158, 52, 94, 230, 210, 126, 137, 177, 240, 59 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 176, 27, 155, 207, 171, 214, 228, 42, 157, 9, 64, 70, 144, 160, 73, 117 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 254, 173, 139, 212, 14, 248, 96, 143, 190, 83, 19, 13, 255, 212, 149, 135 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 234, 249, 223, 11, 190, 114, 106, 40, 169, 240, 189, 73, 254, 135, 208, 166 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 21, 207, 96, 205, 146, 28, 199, 71, 82, 147, 251, 197, 201, 139, 55, 162 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 37, 158, 124, 209, 159, 50, 73, 221, 121, 196, 185, 172, 186, 141, 47, 167 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 166, 208, 89, 197, 99, 176, 179, 37, 41, 241, 153, 8, 235, 132, 92, 255 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 233, 16, 111, 139, 62, 80, 34, 134, 27, 2, 25, 10, 132, 8, 30, 50 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 243, 118, 42, 173, 249, 17, 43, 64, 206, 214, 99, 57, 241, 37, 86, 111 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 15, 52, 62, 70, 143, 254, 38, 127, 94, 5, 103, 161, 80, 56, 224, 150 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 149, 128, 125, 251, 249, 41, 110, 138, 84, 85, 93, 214, 155, 124, 224, 80 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 201, 78, 181, 233, 118, 157, 31, 156, 76, 41, 93, 30, 16, 62, 5, 141 },
                column: "translations",
                value: null);

            migrationBuilder.UpdateData(
                schema: "metadata",
                table: "value_list_items",
                keyColumn: "id",
                keyValue: new byte[] { 18, 236, 189, 32, 213, 253, 220, 159, 165, 26, 10, 233, 41, 177, 240, 231 },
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
