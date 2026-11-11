using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's admin section, part two (docs/THIET-KE-BAN-CA.md section 11.2): the statistics and the players (admin_board_reader), and the guests' switch (game.banca_bot_settings, set by result_setter).
    /// The SQL lives in Persistence/Sql/V349_banca_admin_stats.sql.
    /// </summary>
    public partial class BanCaAdminStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V349_banca_admin_stats.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
