using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker (gid 6, Texas Hold'em), a card game of the table stack: its switch, closed, and its row among the card games
    /// under money model 2. The SQL lives in Persistence/Sql/V110_poker.sql (docs/THIET-KE-POKER.md).
    /// </summary>
    public partial class Poker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V110_poker.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
