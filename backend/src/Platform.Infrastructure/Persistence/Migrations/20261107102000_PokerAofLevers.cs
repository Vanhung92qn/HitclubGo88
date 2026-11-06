using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker AOF's levers and its admin page (gid 426, docs/THIET-KE-POKER-AOF.md section 11): the bias by label, a player's set hand, a
    /// hand's set winner, their log; the admin's board and its set-winner function (SECURITY DEFINER, owned by admin_board_reader and
    /// result_setter). The SQL lives in Persistence/Sql/V313_pokeraof_levers.sql.
    /// </summary>
    public partial class PokerAofLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V313_pokeraof_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
