using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's frog gun (docs/THIET-KE-BAN-CA.md section 10.1): its tables, banca_kill's via 4, and compact_rounds (rebuilt on V344's)
    /// taking a session's guns and their shots.
    /// The SQL lives in Persistence/Sql/V345_banca_cannon.sql.
    /// </summary>
    public partial class BanCaCannon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V345_banca_cannon.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
