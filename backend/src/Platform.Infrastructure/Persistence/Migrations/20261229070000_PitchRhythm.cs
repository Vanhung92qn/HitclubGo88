using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Nhịp Điệu Sân Cỏ (631), the Ktek slot v3 of this line (chat 47, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1060_pitchrhythm.sql.
    /// </summary>
    public partial class PitchRhythm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1060_pitchrhythm.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
