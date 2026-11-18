using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// C5 jackpot step B2 (the owner, 2026-11-18: shared as 305/306): the money of the two-tier C5 jackpot table Xóc Đĩa JP 329, like the
    /// single-tier 324/327 of step B1 — a pop shares the pool of the tier that popped, at the result (jackpot_amount_at_result: the 104's
    /// jackpotAmount), among those on the bonus gate by stake. Widens the two money tables' game checks to {305, 306, 324, 327, 329}. The SQL
    /// lives in Persistence/Sql/V435_live_c5_jackpot_two_tier.sql.
    /// </summary>
    public partial class LiveC5JackpotTwoTier : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V435_live_c5_jackpot_two_tier.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
