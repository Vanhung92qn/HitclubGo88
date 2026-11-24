using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's view of the players' phones (docs/THIET-KE-XAC-MINH-SDT.md §9, Phase 2): phone_admin and its definer functions (the
    /// links, a player's events, the admin's unlink, the bot's day), and the admin's unlink as an event the worker tells its owner of. The
    /// SQL lives in Persistence/Sql/V491_phone_admin.sql.
    /// </summary>
    public partial class PhoneAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V491_phone_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
