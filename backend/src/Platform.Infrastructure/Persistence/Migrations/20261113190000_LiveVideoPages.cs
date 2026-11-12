using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C3a.2: each live game's video ticket keeps the operator's player page it plays on and its real expiry (the
    /// JWT's exp) — <c>game.live_video_token</c>. The SQL lives in Persistence/Sql/V387_live_video_pages.sql.
    /// </summary>
    public partial class LiveVideoPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V387_live_video_pages.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
