using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xi Hoang Gia's virtual guests (docs/THIET-KE-XI-HOANG-GIA.md section 19): game.xidach_guest and game.xidach_guest_bet - crowd names that sit at the
    /// public tables, bet for show and hold real cards -, the checks that a crowd name never sits as a player, holds a position or bets, that a
    /// hand is dealt only to its round's bettors, and the admin board with the guests. The SQL lives in Persistence/Sql/V264_xihoanggia_guests.sql.
    /// </summary>
    public partial class XiHoangGiaGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V264_xihoanggia_guests.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
