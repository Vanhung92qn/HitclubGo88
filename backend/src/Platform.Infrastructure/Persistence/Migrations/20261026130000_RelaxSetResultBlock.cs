using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Retires the set-result real-bettor block in the lab: game.round_has_blocking_stake becomes constant false, so a
    /// forced Tài Xỉu result is no longer refused when a kind-1 account is betting — while sign-up is closed every kind-1
    /// account is the owner's own. The outer sign-up-closed gate (GameResultAdmin.SetAsync, TaiXiuRoundStore.CloseAsync)
    /// is unchanged. The SQL lives in Persistence/Sql/V043_set_result_no_block_lab.sql.
    /// </summary>
    public partial class RelaxSetResultBlock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V043_set_result_no_block_lab.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
