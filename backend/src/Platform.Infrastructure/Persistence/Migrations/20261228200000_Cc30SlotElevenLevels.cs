using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's eleventh bet level, "b" (chat 36, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1000_cc30slot_eleven_levels.sql.
    /// </summary>
    public partial class Cc30SlotElevenLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1000_cc30slot_eleven_levels.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
