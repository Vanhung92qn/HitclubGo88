using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tam Hoa 602's admin page (step TH6 of the lane's plan): its board, game.tamhoa_admin_table, read only, owned by admin_board_reader —
    /// granted the round's columns but the draw and the key —; and its jackpot ask, game.admin_ask_tamhoa_jackpot, owned by jackpot_asker —
    /// both SECURITY DEFINER, EXECUTE for backoffice_app alone. The SQL lives in Persistence/Sql/V792_tamhoa_admin.sql.
    /// </summary>
    public partial class TamHoaAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V792_tamhoa_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
