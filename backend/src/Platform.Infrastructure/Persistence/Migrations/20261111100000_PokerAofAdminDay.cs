using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker AOF's admin page, version 2 (gid 426, docs/THIET-KE-POKER-AOF.md section 11.1): the business day's read (game.poker_admin_day,
    /// SECURITY DEFINER, owned by admin_board_reader). The SQL lives in Persistence/Sql/V314_pokeraof_admin_day.sql.
    /// </summary>
    public partial class PokerAofAdminDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V314_pokeraof_admin_day.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
