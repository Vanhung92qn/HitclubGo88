using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// C5 jackpot step A (the owner, 2026-11-17): the mirror gains a second jackpot meter (Xóc Đĩa JP's MINOR tier beside GRAND) and
    /// the upstream-pop history opens to the three C5 jackpot games (Baccarat 324, Tài Xỉu JP 327, Xóc Đĩa JP 329). Display and the
    /// 1963 pop history only — no money. The SQL lives in Persistence/Sql/V433_live_c5_jackpot.sql.
    /// </summary>
    public partial class LiveC5Jackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V433_live_c5_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
