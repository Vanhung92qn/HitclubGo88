using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The generation-B profile popup's avatar (sixty frames) and the password a player changes itself (chat 03, 2026-12-27). The SQL
    /// lives in Persistence/Sql/V820_player_account_genb.sql.
    /// </summary>
    public partial class PlayerAccountGenB : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V820_player_account_genb.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
