using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa admin set-cầu table (game.xocdia_result_override, per game + room) and the nổ hũ SECURITY DEFINER function
    /// (game.admin_ask_xocdia_jackpot) — P8, LAB. New objects + grants; no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V091_xocdia_set_result_jackpot_admin.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.1, §6).
    /// </summary>
    public partial class XocDiaSetResultJackpotAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V091_xocdia_set_result_jackpot_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
