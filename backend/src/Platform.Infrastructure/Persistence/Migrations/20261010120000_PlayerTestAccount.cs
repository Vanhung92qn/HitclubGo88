using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mark of a test account on a player (review P5.6, C-10): the end-to-end harness's players on production, kept
    /// out of the daily ranking. The SQL lives in Persistence/Sql/V011_player_test_account.sql.
    /// </summary>
    public partial class PlayerTestAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V011_player_test_account.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Identity migrations are forward-only: a mark taken away puts test accounts back on a ranking.");
        }
    }
}
