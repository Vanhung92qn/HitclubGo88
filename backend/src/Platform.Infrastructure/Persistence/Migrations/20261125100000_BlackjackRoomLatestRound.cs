using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A Blackjack room remembers its newest round (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #1): the look at the rooms reads it by its primary key
    /// instead of walking the rounds. The SQL lives in Persistence/Sql/V500_blackjack_room_latest_round.sql.
    /// </summary>
    public partial class BlackjackRoomLatestRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V500_blackjack_room_latest_round.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
