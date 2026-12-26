using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The jackpots of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 on the shared jackpot: their pools, the admin's ask and the admin's board. The SQL
    /// lives in Persistence/Sql/V811_live_gen_b_jackpot.sql.
    /// </summary>
    public partial class LiveGenBJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V811_live_gen_b_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
