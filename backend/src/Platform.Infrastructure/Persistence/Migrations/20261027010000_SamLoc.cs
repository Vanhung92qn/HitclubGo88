using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Brings in Sâm Lốc (gid 2), a card game: its switch, inserted CLOSED, and its row of game.card_game. Data INSERTs
    /// only. The SQL lives in Persistence/Sql/V051_samloc.sql.
    /// </summary>
    public partial class SamLoc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V051_samloc.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
