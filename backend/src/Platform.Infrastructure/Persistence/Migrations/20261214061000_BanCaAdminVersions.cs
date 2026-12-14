using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's admin page for every version (step B2b), deployed on its own after V590: the admin's thirteen functions take the version
    /// first (a lever on a room the version lacks refused by name); banca_pop.game_id loses its DEFAULT 400 and banca_bot_settings its
    /// column id, kept by V590 for the hosts before B2a. The SQL lives in Persistence/Sql/V591_banca_admin_versions.sql.
    /// </summary>
    public partial class BanCaAdminVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V591_banca_admin_versions.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
