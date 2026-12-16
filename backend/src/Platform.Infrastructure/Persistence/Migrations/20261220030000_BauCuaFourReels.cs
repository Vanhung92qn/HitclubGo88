using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua FourReels (2012), the Hitclub and Go88 Bầu Cua (docs/cong/go88/HOP-DONG-BAU-CUA.md §19 H2): its lease row and its switch
    /// closed, its jackpot pool, the four mini-slot cells on game.baucua_round (reel3, reel4 beside Lộc Thú's two) with their CHECKs added
    /// NOT VALID (V641 validates them), the round's trigger keeping them as part of the result, and the admin board showing them. The SQL
    /// lives in Persistence/Sql/V640_baucua_four_reels.sql.
    /// </summary>
    public partial class BauCuaFourReels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V640_baucua_four_reels.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
