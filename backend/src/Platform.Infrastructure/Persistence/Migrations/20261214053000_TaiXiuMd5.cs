using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5 (2100), the house-banked Tài Xỉu of the gen-B portals (step M1): its lease row and switch closed, the commitment of
    /// each round, the house funds (account kind 75, game.house_fund, game.house_fund_move) and 2100's fund, on every database. The SQL
    /// lives in Persistence/Sql/V581_taixiu_md5.sql.
    /// </summary>
    public partial class TaiXiuMd5 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V581_taixiu_md5.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
