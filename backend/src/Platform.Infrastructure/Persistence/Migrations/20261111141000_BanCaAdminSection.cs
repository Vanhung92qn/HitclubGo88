using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's admin section, part one (docs/THIET-KE-BAN-CA.md section 11.2): the day, the sessions and one session, read by admin_board_reader.
    /// The SQL lives in Persistence/Sql/V348_banca_admin_section.sql.
    /// </summary>
    public partial class BanCaAdminSection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V348_banca_admin_section.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
