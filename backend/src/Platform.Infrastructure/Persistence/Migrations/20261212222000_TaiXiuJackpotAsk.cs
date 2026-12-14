using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tai Xiu (100): the admin's ask that a round pop its virtual jackpot (game.admin_ask_taixiu_jackpot, owned by jackpot_asker)
    /// and the pool as the admin's board reads it (game.taixiu_admin_jackpot, owned by admin_board_reader), and the pool's numbers the
    /// owner decided on 2026-12-14 (seed 50,000,000, 100 basis points, no cap), on every database (docs/THIET-KE-HU.md section 13.8).
    /// The SQL lives in Persistence/Sql/V577_taixiu_jackpot_ask.sql.
    /// </summary>
    public partial class TaiXiuJackpotAsk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V577_taixiu_jackpot_ask.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
