using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Chắn and Cờ Úp admin pages' lifetime read report.player_lifetime by the game (docs/THIET-KE-VONG-DOI-DU-LIEU.md, step 11):
    /// game.chan_admin_players and game.coup_admin_players replaced, same signatures; Cờ Úp's win rate over the raw rows P7b keeps
    /// (coupRounds30). The SQL lives in Persistence/Sql/V510_chan_coup_admin_lifetime.sql.
    /// </summary>
    public partial class ChanCoUpAdminLifetime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V510_chan_coup_admin_lifetime.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
