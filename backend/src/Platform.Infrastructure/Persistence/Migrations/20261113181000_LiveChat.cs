using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, live-core-3: the live tables' own chat — <c>game.live_chat</c> (a room a game: its players' lines and its tips,
    /// seven days kept). The SQL lives in Persistence/Sql/V386_live_chat.sql.
    /// </summary>
    public partial class LiveChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V386_live_chat.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
