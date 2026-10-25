using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bau Cua "Loc Thu", gid 16 (docs/THIET-KE-BAU-CUA.md section 4.3): its rounds - inserted with their result, three
    /// animals drawn at the open - bets, gate totals and positions; the ledger's <c>baucua_round_escrow</c> kind; and the
    /// game's lease row and switch, inserted CLOSED. The SQL lives in Persistence/Sql/V021_baucua.sql.
    /// </summary>
    public partial class BauCua : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V021_baucua.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
