using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu (gid 100) set-result gate (P8 level 2): the owner's declared TEST accounts (effective label 6) no longer
    /// block a set, while every other kind-1 account still does. A shared SECURITY INVOKER predicate
    /// game.round_has_blocking_stake(round_id) is used identically by the command-time SECURITY DEFINER gate
    /// (game.live_round_has_real_bettor) and the close-time check in TaiXiuRoundStore.CloseAsync. The SQL lives in
    /// Persistence/Sql/V041_set_result_test_exemption.sql.
    /// </summary>
    public partial class SetResultTestExemption : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V041_set_result_test_exemption.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
