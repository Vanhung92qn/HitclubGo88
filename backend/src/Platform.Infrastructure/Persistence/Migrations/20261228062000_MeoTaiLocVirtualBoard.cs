using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mèo Tài Lộc 605 shows virtual pops in its jackpot history, as 2202 and 2204 do since V996 and 606 since V871 (chat 31,
    /// 2026-12-27). The SQL lives in Persistence/Sql/V862_meotailoc_virtual_board.sql.
    /// </summary>
    public partial class MeoTaiLocVirtualBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V862_meotailoc_virtual_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
