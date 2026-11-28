using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The relay's step 3 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §10): game.live_relay_consumer, the receiving servers and the SHA-256 of each
    /// one's key, given and revoked through two SECURITY DEFINER functions of a NOLOGIN live_relay_keeper. No money. The SQL lives in
    /// Persistence/Sql/V552_live_relay_consumer.sql.
    /// </summary>
    public partial class LiveRelayConsumer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V552_live_relay_consumer.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
