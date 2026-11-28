using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The relay's step 4 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): what a receiving server keeps of its relay — relay_xid on the four relayed
    /// tables (the source's writer of what a row holds) and game.live_relay_cursor (where it goes on from). No money. The SQL lives in
    /// Persistence/Sql/V553_live_relay_receiver.sql.
    /// </summary>
    public partial class LiveRelayReceiver : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V553_live_relay_receiver.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
