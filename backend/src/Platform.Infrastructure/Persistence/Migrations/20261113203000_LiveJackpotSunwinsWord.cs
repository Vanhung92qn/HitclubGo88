using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, live-core-8: a jackpot pop stands only on a Dealer round Sunwin itself popped (is_jackpot) — the pops the old
    /// reading wrote on other rounds removed (stops if any paid). The SQL lives in Persistence/Sql/V431_live_jackpot_sunwins_word.sql.
    /// </summary>
    public partial class LiveJackpotSunwinsWord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V431_live_jackpot_sunwins_word.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
