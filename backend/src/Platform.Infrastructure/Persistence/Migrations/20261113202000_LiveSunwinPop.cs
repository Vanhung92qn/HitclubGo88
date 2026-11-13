using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, live-core-7: every Sunwin jackpot pop the feed saw on 305 and 306, kept for ever, written once (the clients'
    /// jackpot history). The SQL lives in Persistence/Sql/V430_live_sunwin_pop.sql.
    /// </summary>
    public partial class LiveSunwinPop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V430_live_sunwin_pop.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
