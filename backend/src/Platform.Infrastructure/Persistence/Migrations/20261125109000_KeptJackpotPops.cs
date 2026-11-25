using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A jackpot history keeps its pops when P7b takes their rows (docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.5, step 10): three tables,
    /// game.slot_pop_kept, game.cc30_slot_pop_kept and game.banca_pop_kept, and ledger.compact_rounds copying a batch's pops into them
    /// in the batch's own transaction, before its deletes. The SQL lives in Persistence/Sql/V509_kept_jackpot_pops.sql.
    /// </summary>
    public partial class KeptJackpotPops : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V509_kept_jackpot_pops.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
