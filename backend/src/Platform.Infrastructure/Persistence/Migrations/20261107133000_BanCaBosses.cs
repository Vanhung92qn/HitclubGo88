using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's rooms 3 and 4 (docs/THIET-KE-BAN-CA.md section 10.1): the two jackpots' settings, the bosses' awards (dragon balls, yin-yang
    /// coins, the frog's stages), the pops, each desk's frog, and a via on game.banca_kill (the frog's roar).
    /// The SQL lives in Persistence/Sql/V343_banca_bosses.sql.
    /// </summary>
    public partial class BanCaBosses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V343_banca_bosses.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
