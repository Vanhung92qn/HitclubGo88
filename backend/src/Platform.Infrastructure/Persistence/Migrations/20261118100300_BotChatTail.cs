using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bot chat rooms' last lines, one row a room, kept across a deploy (docs/THIET-KE-QUAN-LY-BOT.md section 7.2). The SQL lives in Persistence/Sql/V443_bot_chat_tail.sql.
    /// </summary>
    public partial class BotChatTail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V443_bot_chat_tail.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
