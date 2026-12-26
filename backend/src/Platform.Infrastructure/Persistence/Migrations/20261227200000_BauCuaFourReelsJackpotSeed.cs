using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua 2012 (FourReels): its jackpot starts again at 50,000,000, so that the lobby's jackpot table shows it. The SQL lives in Persistence/Sql/V980_baucua_four_reels_jackpot_seed.sql.
    /// </summary>
    public partial class BauCuaFourReelsJackpotSeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V980_baucua_four_reels_jackpot_seed.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
