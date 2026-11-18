using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// C5 jackpot step B1 (the owner, 2026-11-17): the money of the single-tier C5 jackpot tables Baccarat 324 and Tài Xỉu JP 327, like
    /// Sunwin's 305/306 — a pop shares the pool the round froze at the lock (jackpot_amount_at_result) among those on the popped gates by
    /// stake. Widens the two money tables' game checks to {305, 306, 324, 327}; the two-tier Xóc Đĩa JP 329 waits for step B2. The SQL
    /// lives in Persistence/Sql/V434_live_c5_jackpot_money.sql.
    /// </summary>
    public partial class LiveC5JackpotMoney : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V434_live_c5_jackpot_money.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
