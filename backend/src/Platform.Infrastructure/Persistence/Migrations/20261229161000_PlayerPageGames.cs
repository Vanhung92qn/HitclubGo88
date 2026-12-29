using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's page of a player names the games that came after it, counts them in the lifetime, and shows an open Đào Vàng session
    /// (the lead, 2026-12-29; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2). The SQL lives in Persistence/Sql/V1133_player_page_games.sql.
    /// </summary>
    public partial class PlayerPageGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1133_player_page_games.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
