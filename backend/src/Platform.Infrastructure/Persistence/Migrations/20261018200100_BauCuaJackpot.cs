using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua's jackpot on the core (docs/THIET-KE-HU.md, "Bầu Cua theo Mô hình A", LAB ONLY): the two pools, Lộc Thú's slot
    /// reels on the round's row, the one exception to a round's fixed result (a popped ask's pattern, at the close of a round
    /// without any position). On main since 2026-10-22 (the owner's order). The SQL lives in
    /// Persistence/Sql/V032_baucua_jackpot.sql.
    /// </summary>
    public partial class BauCuaJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V032_baucua_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
