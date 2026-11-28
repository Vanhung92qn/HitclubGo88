using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The relay's step 2 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): the four tables the relay hands to the receiving servers —
    /// game.live_round, game.live_video_token, game.volta_match, game.volta_feed — take written_xid, the transaction that wrote each row
    /// last, set by the writers and asserted by a trigger; game.volta_match its index. No money. The SQL lives in
    /// Persistence/Sql/V550_live_relay_written_xid.sql.
    /// </summary>
    public partial class LiveRelayWrittenXid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V550_live_relay_written_xid.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
