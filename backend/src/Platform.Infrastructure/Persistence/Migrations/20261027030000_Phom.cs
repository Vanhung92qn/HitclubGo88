using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phỏm (gid 8): its switch, inserted closed, and its row of game.card_game — a card game hosted by its tables. Two
    /// rows, no lock a running round holds. The SQL lives in Persistence/Sql/V070_phom.sql (docs/HOP-DONG-PHOM.md).
    /// </summary>
    public partial class Phom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V070_phom.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
