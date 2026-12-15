using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Dách's "chống non" setting keyed by player and version (docs/cong/THIET-KE-XI-DACH-DOI-B.md section 8.6, step X1): game_id on
    /// game.xidach_setting (the existing rows are 422's), the key (player_id, game_id), the score's CHECK widened to the family's 16..21; the
    /// key on the player alone and the DEFAULT kept for the deploy's window, until V721. The SQL lives in
    /// Persistence/Sql/V720_xidach_setting_per_version.sql.
    /// </summary>
    public partial class XiDachSettingPerVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V720_xidach_setting_per_version.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
