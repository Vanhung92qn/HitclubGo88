using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Long Tu 612's guests and their chat (ticket 25 of đợt 4): a new version of the bot settings with a row for 612 — 160 standing
    /// guests at the peak, no seat, chat on. Display only: no bet, no row, no money. The SQL lives in
    /// Persistence/Sql/V942_longtu_bot_settings.sql.
    /// </summary>
    public partial class LongTuBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V942_longtu_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
