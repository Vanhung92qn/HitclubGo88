using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cò Quay Nga 611's virtual table (the lead's ticket 24 of 2026-12-27; contract §8.5): a new version of the bot settings with game
    /// 611's row — 120 standing guests of ten minutes, 80 % of them betting a round, chat at 600 lines an hour —, every other game's row
    /// copied as it stands. The SQL lives in Persistence/Sql/V931_russianroulette_bot_settings.sql.
    /// </summary>
    public partial class RussianRouletteBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V931_russianroulette_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
