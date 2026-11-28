using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// game.live_round (written_xid), built CONCURRENTLY (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): the relay's source reads the round
    /// mirror by the transaction that wrote each row. Outside a transaction, as V507 and V508 — CONCURRENTLY runs in none —, a command a
    /// statement, each safe to run twice. The SQL lives in Persistence/Sql/V551_live_relay_round_index.sql.
    /// </summary>
    public partial class LiveRelayRoundIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in EmbeddedSql.ReadStatements("V551_live_relay_round_index.sql"))
            {
                migrationBuilder.Sql(statement, suppressTransaction: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
