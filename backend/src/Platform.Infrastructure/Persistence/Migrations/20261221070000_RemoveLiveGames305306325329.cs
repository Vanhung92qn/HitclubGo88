using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu Live (305), Xóc Đĩa Live (306), Volta S (325) and Xóc Đĩa Jackpot (329) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2,
    /// package 2G): their switches, the rows that point at them, and their lease rows; refused while one of them has a live betting round,
    /// an escrow holding coins or a crowd pool. The Live tables' rows stay, and the relay goes on writing them. The SQL lives in
    /// Persistence/Sql/V736_remove_live_games_305_306_325_329.sql.
    /// </summary>
    public partial class RemoveLiveGames305306325329 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V736_remove_live_games_305_306_325_329.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
