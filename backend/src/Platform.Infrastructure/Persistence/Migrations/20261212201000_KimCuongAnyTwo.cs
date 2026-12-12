using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Kim Cương AnyTwo (2202), the Hitclub and Go88 version of Kim Cương (docs/cong/go88/THIET-KE-SOCKET-MINI.md section 4, step 1):
    /// its jackpots and its switch closed, on every database. The SQL lives in Persistence/Sql/V571_kimcuong_anytwo.sql.
    /// </summary>
    public partial class KimCuongAnyTwo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V571_kimcuong_anytwo.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
