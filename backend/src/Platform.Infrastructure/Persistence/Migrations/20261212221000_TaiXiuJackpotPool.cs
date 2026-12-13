using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tai Xiu (100): its virtual jackpot's pool row for the gen-B portals (docs/cong/go88/THIET-KE-SOCKET-MINI.md section 4, step 4),
    /// a state row in game.jackpot_pool and never a ledger account, on every database. The SQL lives in
    /// Persistence/Sql/V576_taixiu_jackpot_pool.sql.
    /// </summary>
    public partial class TaiXiuJackpotPool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V576_taixiu_jackpot_pool.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
