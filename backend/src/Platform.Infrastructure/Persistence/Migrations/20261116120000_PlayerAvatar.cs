using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live 3-game polish (the owner, 2026-11-16): the player's chosen avatar — a nullable column with a 1..20 check and a column grant.
    /// The SQL lives in Persistence/Sql/V432_player_avatar.sql.
    /// </summary>
    public partial class PlayerAvatar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V432_player_avatar.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
