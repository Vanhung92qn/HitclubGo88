using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What one player did with one news item (ticket 01 of batch 4, work 5): the generation-B mailbox shows the admin's news as its
    /// "system" mails, so a read and a hide are kept per player beside the one news row. The SQL lives in
    /// Persistence/Sql/V833_lobby_news_state.sql.
    /// </summary>
    public partial class LobbyNewsState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V833_lobby_news_state.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
