using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Removes Poker AOF (426), Keno (415) and Xì Dách Hoàng Gia (422) from this line: their switches, their lease rows and every row
    /// that points at one of their switches and holds no money; refused while one of them holds coins, a crowd pool or a house fund.
    /// Their tables and the ledger stay. The SQL lives in Persistence/Sql/V733_remove_games_426_415_422.sql.
    /// </summary>
    public partial class RemoveGames426And415And422 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V733_remove_games_426_415_422.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
