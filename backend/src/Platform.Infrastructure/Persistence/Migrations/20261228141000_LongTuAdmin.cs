using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Long Tu 612's chỉnh cầu board (ticket 25 of đợt 4): game.longtu_admin_table, the one window the admin host reads the game through —
    /// the round with the cards TURNED OVER only, its cells and their quotes, its real bettors, the settled rounds and the set results
    /// waiting. The SQL lives in Persistence/Sql/V941_longtu_admin.sql.
    /// </summary>
    public partial class LongTuAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V941_longtu_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
