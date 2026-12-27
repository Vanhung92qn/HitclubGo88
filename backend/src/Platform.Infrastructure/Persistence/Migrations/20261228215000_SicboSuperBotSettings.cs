using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo Super 3407's virtual seats, standing guests and chat: a new bot settings version with the game's row
    /// (docs/cong/go88/HOP-DONG-SICBO-SUPER.md §11). The SQL lives in Persistence/Sql/V1010_sicbo_super_bot_settings.sql.
    /// </summary>
    public partial class SicboSuperBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1010_sicbo_super_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
