using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A pop by the game's rule is Tài Xỉu's (100) alone (Phiếu B M3-b, 2026-12-18): ck_jackpot_pop_rule_game on game.jackpot_pop, validated
    /// in one step (no row breaks it on either portal). The SQL lives in Persistence/Sql/V774_jackpot_pop_rule_game.sql.
    /// </summary>
    public partial class JackpotPopRuleGame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V774_jackpot_pop_rule_game.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
