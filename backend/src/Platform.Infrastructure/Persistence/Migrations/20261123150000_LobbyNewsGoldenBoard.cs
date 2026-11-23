using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The daily golden board's news (News &amp; Mail lane, Phase 2c): lobby.news.source gains 3. The SQL lives in
    /// Persistence/Sql/V485_news_golden_board.sql.
    /// </summary>
    public partial class LobbyNewsGoldenBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V485_news_golden_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
