using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Number Game 609 (a new family, the Hitclub and Go88 vgnb_1002; ticket 21 of round 4, the lead 2026-12-27): its rounds and their
    /// three segments — one betting window and one ball each, the segment's id being the wire's odds.id —, positions keyed by the segment
    /// that settles them, bets, pending set results, escrow kind 81, its lease row and its switch closed, on every database. The SQL lives
    /// in Persistence/Sql/V900_number_game.sql.
    /// </summary>
    public partial class NumberGame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V900_number_game.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
