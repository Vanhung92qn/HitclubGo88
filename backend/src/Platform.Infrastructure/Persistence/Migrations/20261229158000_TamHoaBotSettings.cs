using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tam Hoa 602's guests, who bet and talk at its virtual table (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5; the lead, 2026-12-29): a new bot
    /// settings version. The SQL lives in Persistence/Sql/V1130_tamhoa_bot_settings.sql.
    /// </summary>
    public partial class TamHoaBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1130_tamhoa_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
