using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rồng Hổ Ktek under the canonical id 2507 (docs/cong/go88/HOP-DONG-RONG-HO-3919.md): its switch, closed, and its lease row, on the
    /// family's own tables (V100) — widened for a version with nineteen gates, no slot gems and an MD5 commitment of its own. The SQL
    /// lives in Persistence/Sql/V1075_rongho_ktek.sql.
    /// </summary>
    public partial class RongHoKtek : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1075_rongho_ktek.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
