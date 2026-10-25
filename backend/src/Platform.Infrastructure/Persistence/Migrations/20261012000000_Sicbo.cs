using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo, gid 407 (docs/THIET-KE-SICBO.md §4.3): its rounds — inserted with their result and the MD5 of it — bets, gate
    /// totals and positions; the ledger's <c>sicbo_round_escrow</c> kind; and the game's lease row and switch, inserted
    /// CLOSED. The SQL lives in Persistence/Sql/V014_sicbo.sql.
    /// </summary>
    public partial class Sicbo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V014_sicbo.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
