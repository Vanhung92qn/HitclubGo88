using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What the admin page 'Bot & ban ao' reads of the bots' stock: the crowd's names, the wallet bots, Tai Xiu's crowd (admin_board_reader's). The SQL lives in Persistence/Sql/V442_bot_admin_readers.sql.
    /// </summary>
    public partial class BotAdminReaders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V442_bot_admin_readers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
