using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rong Ho's admin levers are for the round running now: a set result names its round and is written by
    /// game.admin_set_rongho_result (owned by the NOLOGIN result_setter); the jackpot ask says why it refused and refuses a
    /// round a wallet bet the asked gate in; the board shows the round's gates, gems and levers. Two columns, CHECKs on a small
    /// table, a role, functions and grants; no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V104_rongho_running_round.sql (docs/THIET-KE-RONG-HO.md section 8).
    /// </summary>
    public partial class RongHoRunningRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V104_rongho_running_round.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
