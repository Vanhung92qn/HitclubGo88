using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu (gid 100) admin board read (P8 level 2): CREATE OR REPLACE of game.taixiu_admin_table(gid) so the chỉnh cầu
    /// page can show the table like the game board — the whole-round TÀI/XỈU totals, and a bettor list of real + marketing
    /// accounts only, each with username, balance, lifetime P/L and last-login IP. Still the admin host's only read-only
    /// SECURITY DEFINER window onto the round. The SQL lives in Persistence/Sql/V040_taixiu_admin_table_board.sql.
    /// </summary>
    public partial class TaiXiuAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V040_taixiu_admin_table_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
