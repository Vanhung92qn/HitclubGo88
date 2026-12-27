using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Baccarat Classic 2420's guests and their chat (ticket 43; docs/cong/go88/HOP-DONG-BACCARAT-3997.md §11): a new bot settings version with
    /// 2420's row, the family's measured crowd moved from Kim Tài 420, whose place it gives back. The SQL lives in
    /// Persistence/Sql/V1041_baccarat_classic_bot_settings.sql.
    /// </summary>
    public partial class BaccaratClassicBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1041_baccarat_classic_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
