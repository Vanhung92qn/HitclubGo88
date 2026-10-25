using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua admin set-result and jackpot-pop (P8, LAB): a new table game.baucua_result_override (the pending result the
    /// close forces, mirroring taixiu_result_override) and a SECURITY DEFINER function game.admin_ask_baucua_jackpot the
    /// admin host may EXECUTE to ask a pop of the open round. New table + function + grants; no lock a running round holds.
    /// The SQL lives in Persistence/Sql/V047_baucua_set_result_jackpot_admin.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    /// </summary>
    public partial class BauCuaSetResultJackpotAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V047_baucua_set_result_jackpot_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
