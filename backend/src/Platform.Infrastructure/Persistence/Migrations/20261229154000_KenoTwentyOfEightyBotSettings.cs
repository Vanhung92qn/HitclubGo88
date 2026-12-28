using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Keno 2415's guests (docs/cong/go88/HOP-DONG-KENO.md §6.1): a new bot settings version with 2415's row — guests shown placing tickets on
    /// the page's board and talking in its chat —, taking no place from any other game. The SQL lives in
    /// Persistence/Sql/V1126_keno_twenty_of_eighty_bot_settings.sql.
    /// </summary>
    public partial class KenoTwentyOfEightyBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1126_keno_twenty_of_eighty_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
