using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tiến Lên HeavyBombs (2001), Đếm Lá of the Hitclub and Go88 portals (docs/cong/go88/THIET-KE-BAN-CHOI.md section 4, step B4): its row
    /// of game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V583_tienlen_heavy_bombs.sql.
    /// </summary>
    public partial class TienLenHeavyBombs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V583_tienlen_heavy_bombs.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
