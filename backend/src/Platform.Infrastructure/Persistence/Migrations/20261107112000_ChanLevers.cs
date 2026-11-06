using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Chắn's levers: the game's settings (the bias by label, the bots' switch), a player's order for its next round (Thiên Ù, win early,
    /// never win) and a round's steer (the deck dealt, the stock policy) — new tables, triggers, grants. The SQL lives in
    /// Persistence/Sql/V322_chan_levers.sql (docs/THIET-KE-CHAN.md section 15).
    /// </summary>
    public partial class ChanLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V322_chan_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
