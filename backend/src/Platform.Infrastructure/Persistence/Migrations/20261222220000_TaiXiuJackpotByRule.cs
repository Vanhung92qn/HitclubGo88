using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu 100's jackpot pops by the round's own result too (docs/THIET-KE-HU.md section 13.8): game.jackpot_pop.origin (1 an
    /// operator's ask, 2 the game's rule), its checks, the trigger that keeps a row born popped a rule's, platform_app's INSERT on the
    /// columns a rule's pop writes, and the admin board's origin. The SQL lives in Persistence/Sql/V772_taixiu_jackpot_by_rule.sql.
    /// </summary>
    public partial class TaiXiuJackpotByRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V772_taixiu_jackpot_by_rule.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
