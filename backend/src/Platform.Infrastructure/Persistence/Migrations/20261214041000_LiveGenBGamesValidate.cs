using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V587's four live CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the feeds' and the hosts' writes go on), as
    /// V227 is to V226. The SQL lives in Persistence/Sql/V588_live_genb_games_validate.sql.
    /// </summary>
    public partial class LiveGenBGamesValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V588_live_genb_games_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
