using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Removes Roulette 3D (427) and Rồng Hổ on the Dual socket (507) from this line: their switches, their lease rows and every row
    /// that points at one of their switches and holds no money; refused while one of them holds coins, a Rồng Hổ round is not ended,
    /// or one of them has a crowd pool or a house fund. Their tables and the ledger stay. The SQL lives in
    /// Persistence/Sql/V734_remove_games_427_507.sql.
    /// </summary>
    public partial class RemoveGames427And507 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V734_remove_games_427_507.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
