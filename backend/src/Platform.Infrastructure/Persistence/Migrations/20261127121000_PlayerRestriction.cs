using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's player detail page, part B1 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3, §6): identity.player_restriction, player_admin's
    /// functions (lock, unlock, forced logout, a new password, a new name, closing for good), status 3 and revocation 8. The SQL lives in
    /// Persistence/Sql/V541_player_restriction.sql.
    /// </summary>
    public partial class PlayerRestriction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V541_player_restriction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
