using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu (gid 100) admin set-result (P8 level 2): a game.taixiu_result_override table the game host consumes inside
    /// the close transaction, a narrow SECURITY DEFINER gate (game.live_round_has_real_bettor) the admin host may EXECUTE,
    /// and the backoffice_app / platform_app grants. The SQL lives in Persistence/Sql/V037_taixiu_result_override.sql.
    /// </summary>
    public partial class TaiXiuResultOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V037_taixiu_result_override.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
