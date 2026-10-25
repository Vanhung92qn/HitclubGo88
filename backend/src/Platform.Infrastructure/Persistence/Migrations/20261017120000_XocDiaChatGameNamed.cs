using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa's chat lines name their game: the DEFAULT 14 V027 gave game.xocdia_chat.game_id goes (docs/THIET-KE-XOC-DIA.md
    /// §12). The SQL lives in Persistence/Sql/V029_xocdia_chat_game_named.sql.
    /// </summary>
    public partial class XocDiaChatGameNamed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V029_xocdia_chat_game_named.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
