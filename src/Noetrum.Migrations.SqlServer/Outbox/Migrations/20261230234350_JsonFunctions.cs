using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Noetrum.Migrations.SqlServer.Outbox.Migrations
{
    /// <inheritdoc />
    public partial class JsonFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(JsonFunctionSql.CreateMatches);
            migrationBuilder.Sql(JsonFunctionSql.CreateTime);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(JsonFunctionSql.Drop);
        }
    }
}
