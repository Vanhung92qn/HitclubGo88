using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// game.card_round (table_id), built CONCURRENTLY as V507's: the foreign key that checks each card table ledger.compact_card_tables
    /// deletes looks up its rounds by it. The SQL lives in Persistence/Sql/V508_card_round_table_index.sql.
    /// </summary>
    public partial class CardRoundTableIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in EmbeddedSql.ReadStatements("V508_card_round_table_index.sql"))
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
