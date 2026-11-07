using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Chắn's admin page: game.chan_admin_table and game.chan_admin_round, SECURITY DEFINER owned by admin_board_reader, executed by
    /// backoffice_app — the board and one round, every card in them for the admin host to replay. The SQL lives in
    /// Persistence/Sql/V323_chan_admin_board.sql (docs/THIET-KE-CHAN.md section 15.5).
    /// </summary>
    public partial class ChanAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V323_chan_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
