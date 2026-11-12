using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, live-core-3: the live games' tips — <c>game.live_tip</c>, the account kind 74 (live_tips) and its one account; a
    /// tip is one transfer from the player's main account, referenced as 33. The SQL lives in Persistence/Sql/V385_live_tips.sql.
    /// </summary>
    public partial class LiveTips : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V385_live_tips.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
