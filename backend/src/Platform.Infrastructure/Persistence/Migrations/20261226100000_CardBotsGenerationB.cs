using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The generation-B card games' bots on (the owner, 2026-12-18): the rows of game.card_bot_settings of 603, 604, 2002, 2004, 2005, 2007
    /// and 2008, and Poker 6's row turned on while still the seed's. The SQL lives in Persistence/Sql/V764_card_bots_generation_b.sql.
    /// </summary>
    public partial class CardBotsGenerationB : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V764_card_bots_generation_b.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
