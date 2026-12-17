using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bát Môn 601's admin page (step B6 of the lane's plan): its board, game.batmon_admin_table, read only, owned by admin_board_reader; and
    /// its jackpot ask, game.admin_ask_batmon_jackpot, owned by jackpot_asker — both SECURITY DEFINER, EXECUTE for backoffice_app alone. The
    /// SQL lives in Persistence/Sql/V752_batmon_admin.sql.
    /// </summary>
    public partial class BatMonAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V752_batmon_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
