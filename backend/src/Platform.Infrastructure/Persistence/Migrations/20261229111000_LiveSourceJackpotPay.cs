using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A pop of HITCLUB's jackpot is shared at Live Tài Xỉu 2305 and Live Xóc Đĩa 2306: from which round on (none, until it is set), what came of
    /// each pop, and the guests kept at a close to share it with. The SQL lives in Persistence/Sql/V813_live_source_jackpot_pay.sql.
    /// </summary>
    public partial class LiveSourceJackpotPay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V813_live_source_jackpot_pay.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
