using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa Tứ Linh's jackpot pool on the shared core (docs/THIET-KE-HU.md model A — LAB ONLY). The SQL lives in
    /// Persistence/Sql/V033_xocdia_jackpot.sql.
    /// </summary>
    public partial class XocDiaJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V033_xocdia_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
