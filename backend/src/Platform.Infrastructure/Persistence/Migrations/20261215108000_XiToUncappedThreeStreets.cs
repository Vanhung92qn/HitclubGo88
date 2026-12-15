using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Tố UncappedThreeStreets (2007), the Hitclub and Go88 version of Xì Tố (docs/cong/SO-LUAT-NHOM-A.md section 16.1, step X2): its row
    /// of game.card_game (money model 2, the table stack) and its switch closed, on every database. The SQL lives in
    /// Persistence/Sql/V607_xito_uncapped_three_streets.sql.
    /// </summary>
    public partial class XiToUncappedThreeStreets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V607_xito_uncapped_three_streets.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
