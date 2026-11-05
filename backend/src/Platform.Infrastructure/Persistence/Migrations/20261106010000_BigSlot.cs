using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The big slots (docs/THIET-KE-SLOT-LON.md section 6): Than Tai's jackpots and its switch, inserted CLOSED; what a spin's row
    /// says of free spins and a bonus round; free spins as a right per player, game and stake; X2's gambles and picks; a game's
    /// X2 lose lever; the ledger's <c>slot_gamble_escrow</c> kind (62). The SQL lives in Persistence/Sql/V220_bigslot.sql.
    /// </summary>
    public partial class BigSlot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V220_bigslot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: spins and gambles hold money's history.");
        }
    }
}
