using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card tables (docs/THIET-KE-P6.md §5.5): table servers' slots, tables and seats, a round's row and its seats,
    /// the answer of a round id's hold, reports and notices; the ledger's <c>table_hold</c> kind; and the switch of game 1
    /// (Tiến Lên Miền Nam), inserted CLOSED. The SQL lives in Persistence/Sql/V013_card_tables.sql.
    /// </summary>
    public partial class CardTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V013_card_tables.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
