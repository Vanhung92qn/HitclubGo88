using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7c, the Tài Xỉu crowd tier: player kind 3 (crowd), game.crowd_settings, game.crowd_pool, game.crowd_chunk, and the bot
    /// login keeper for kinds 2 and 3. The SQL lives in Persistence/Sql/V019_crowd.sql.
    /// </summary>
    public partial class Crowd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V019_crowd.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Migrations are forward-only.");
        }
    }
}
