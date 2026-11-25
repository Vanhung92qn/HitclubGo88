using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A Poker AOF table remembers its newest hand (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2b): the driver's look at the tables reads it by its
    /// primary key instead of walking the hands. The SQL lives in Persistence/Sql/V502_poker_table_latest_hand.sql.
    /// </summary>
    public partial class PokerTableLatestHand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V502_poker_table_latest_hand.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
