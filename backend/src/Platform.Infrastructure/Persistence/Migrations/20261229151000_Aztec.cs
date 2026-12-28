using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Kho Báu Aztec (635), the first C6 game of this line and the family's second version with no jackpot (chat 53,
    /// 2026-12-28). The SQL lives in Persistence/Sql/V1105_aztec.sql.
    /// </summary>
    public partial class Aztec : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1105_aztec.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
