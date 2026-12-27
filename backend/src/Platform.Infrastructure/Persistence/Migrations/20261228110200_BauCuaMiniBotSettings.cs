using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bau Cua Mini 4012's guests and their chat: a new version of the bot settings with its row added, no seat and 120 standing guests.
    /// The SQL lives in Persistence/Sql/V912_baucua_mini_bot_settings.sql.
    /// </summary>
    public partial class BauCuaMiniBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V912_baucua_mini_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
