using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Liêng ThreeBettingRounds (2005), the Hitclub and Go88 version of Liêng (docs/cong/SO-LUAT-NHOM-A.md section 14.5, step L2): its row
    /// of game.card_game (money model 2, the table stack) and its switch closed, on every database. The SQL lives in
    /// Persistence/Sql/V604_lieng_three_betting_rounds.sql.
    /// </summary>
    public partial class LiengThreeBettingRounds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V604_lieng_three_betting_rounds.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
