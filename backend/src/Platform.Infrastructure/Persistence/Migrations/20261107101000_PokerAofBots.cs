using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker AOF's bots (gid 426, docs/THIET-KE-POKER-AOF.md section 10): one row of settings per game of the family's cc30 tables, inserted
    /// OFF. The SQL lives in Persistence/Sql/V312_pokeraof_bots.sql.
    /// </summary>
    public partial class PokerAofBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V312_pokeraof_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
