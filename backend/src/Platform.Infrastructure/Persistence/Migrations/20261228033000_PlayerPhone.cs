using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The phone number a player activates in the generation-B account popup, and the admin's sight of its open code (chat 03,
    /// package 3b, 2026-12-27). The SQL lives in Persistence/Sql/V823_player_phone.sql.
    /// </summary>
    public partial class PlayerPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V823_player_phone.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
