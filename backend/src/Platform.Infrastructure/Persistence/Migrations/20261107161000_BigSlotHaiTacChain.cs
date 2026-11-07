using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Tặc's chain of free spins on the family's live tables (docs/THIET-KE-SLOT-LON.md section 18, HT8, HT9): stuck reels and the
    /// chain's multiplier on game.slot_free_spin and game.slot_spin, columns with constant defaults and CHECKs NOT VALID (no rewrite, no
    /// scan), the free spins' guard rebuilt from V220. The SQL lives in Persistence/Sql/V226_haitac_chain.sql.
    /// </summary>
    public partial class BigSlotHaiTacChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V226_haitac_chain.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
