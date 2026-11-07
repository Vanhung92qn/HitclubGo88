using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live games (gid 305, 306, 323, docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2, Pha A): the token vault the worker's broker keeps
    /// fresh — <c>game.live_token_vault</c> (the account session's access token) and <c>game.live_video_token</c> (each game's
    /// short-lived video ticket). An operational cache of derived tokens, not money: the seed lives in the VPS .env. The SQL
    /// lives in Persistence/Sql/V350_live_token_vault.sql. V350: the Live lane's own number (reserved block V350-V359).
    /// </summary>
    public partial class LiveTokenVault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V350_live_token_vault.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
