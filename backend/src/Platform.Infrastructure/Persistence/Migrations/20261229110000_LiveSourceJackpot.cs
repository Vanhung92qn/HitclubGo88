using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 show the jackpot of HITCLUB's own tables: the source's pops kept, its number read from the
    /// rounds, the admin's ask refused while it is shown. The SQL lives in Persistence/Sql/V812_live_source_jackpot.sql.
    /// </summary>
    public partial class LiveSourceJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V812_live_source_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
