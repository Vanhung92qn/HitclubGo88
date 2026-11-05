using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rong Ho's admin board shows who plays: the round's real players with their username, label, balance, lifetime net and
    /// IP, their stake on each gate, what the round returned them and their share of a pop; the settled round stays on the
    /// board until the next opens. A read-only definer function replaced and three column grants; no lock a running round
    /// holds. The SQL lives in Persistence/Sql/V105_rongho_admin_players.sql.
    /// </summary>
    public partial class RongHoAdminPlayers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V105_rongho_admin_players.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
