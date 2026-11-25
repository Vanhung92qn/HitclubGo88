using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// game.card_seat (table_id), built CONCURRENTLY (docs/THIET-KE-P7B-BAN-BAI.md, step 12 part (b)): the foreign key that checks each card
    /// table ledger.compact_card_tables deletes looks up its sittings by it. Outside a transaction — CONCURRENTLY runs in none —, a command
    /// a statement, each safe to run twice (LiveMigration repeats a migration that gave way whole). The first migration of the platform to
    /// suppress its transaction. The SQL lives in Persistence/Sql/V507_card_seat_table_index.sql.
    /// </summary>
    public partial class CardSeatTableIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in EmbeddedSql.ReadStatements("V507_card_seat_table_index.sql"))
            {
                migrationBuilder.Sql(statement, suppressTransaction: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
