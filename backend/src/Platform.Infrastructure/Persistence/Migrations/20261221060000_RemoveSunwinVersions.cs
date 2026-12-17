using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sunwin's versions of four families leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2F): Bầu Cua 16 and 12, Xóc Đĩa
    /// 14 and 9, Lô Đề 303 and Aviator 506 — their switches, the rows that point at them, and their lease rows; refused while one of them
    /// has a live round or draw, a crowd pool or a house fund. The SQL lives in Persistence/Sql/V735_remove_sunwin_versions.sql.
    /// </summary>
    public partial class RemoveSunwinVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V735_remove_sunwin_versions.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
