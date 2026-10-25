using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's account features: the lobby schema — a player's game history settings, its mail, and the news
    /// (docs/HOP-DONG-TAI-KHOAN-SANH.md §2-§3). The SQL lives in Persistence/Sql/V035_lobby_account.sql.
    /// </summary>
    public partial class LobbyAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V035_lobby_account.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
