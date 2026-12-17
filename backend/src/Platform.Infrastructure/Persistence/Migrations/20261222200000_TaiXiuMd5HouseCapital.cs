using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5 (2100) pays out of the house's capital (the owner, 2026-12-17): the precondition that no house fund ever moved, and
    /// the admin page's window onto the game, game.taixiu_md5_admin. The SQL lives in Persistence/Sql/V770_taixiu_md5_house_capital.sql.
    /// </summary>
    public partial class TaiXiuMd5HouseCapital : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V770_taixiu_md5_house_capital.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
