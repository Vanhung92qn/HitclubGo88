using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sâm Lốc PairStraights (2002), the Hitclub and Go88 version of Sâm Lốc (docs/cong/SO-LUAT-NHOM-A.md section 12.6, step 2d): its
    /// row of game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V572_samloc_pair_straights.sql.
    /// </summary>
    public partial class SamLocPairStraights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V572_samloc_pair_straights.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
