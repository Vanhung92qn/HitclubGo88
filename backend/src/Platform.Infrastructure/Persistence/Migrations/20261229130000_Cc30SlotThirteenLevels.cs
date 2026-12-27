using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's twelfth and thirteenth bet levels, which Sư Tử Hộ Vệ (634) needs (chat 51, 2026-12-27). The SQL
    /// lives in Persistence/Sql/V1080_cc30slot_thirteen_levels.sql.
    /// </summary>
    public partial class Cc30SlotThirteenLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1080_cc30slot_thirteen_levels.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
