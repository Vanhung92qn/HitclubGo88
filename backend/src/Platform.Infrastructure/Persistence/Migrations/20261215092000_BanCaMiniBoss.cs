using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Thần's (2400) mini boss and lucky fish (step B3b), deployed after V600 and before V602: game.banca_miniboss (a boss's pieces
    /// broken, by conditional update), game.banca_award kind 4 (a hit on the boss: a fin or a piece) and game.banca_kill.lucky, the new
    /// and widened CHECKs NOT VALID — V602 validates them. The SQL lives in Persistence/Sql/V601_banca_mini_boss.sql.
    /// </summary>
    public partial class BanCaMiniBoss : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V601_banca_mini_boss.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
