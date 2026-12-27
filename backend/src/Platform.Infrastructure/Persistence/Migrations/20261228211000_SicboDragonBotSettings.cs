using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo Dragon 2407's guests and their chat (ticket 37; docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §8): a new bot settings version with
    /// 2407's row, the family's measured crowd moved from 407, whose place it gives back. The SQL lives in
    /// Persistence/Sql/V1006_sicbo_dragon_bot_settings.sql.
    /// </summary>
    public partial class SicboDragonBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1006_sicbo_dragon_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
