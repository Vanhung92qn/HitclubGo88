using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua Bonus (3012): a bonus cell's profit is 2 at least (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §1, pm ≥ 2), as Games.BauCua
    /// BonusCell holds it — a CHECK of its own beside V710's shape, added NOT VALID (V713 validates it). The SQL lives in
    /// Persistence/Sql/V712_baucua_bonus_profit.sql.
    /// </summary>
    public partial class BauCuaBonusProfit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V712_baucua_bonus_profit.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
