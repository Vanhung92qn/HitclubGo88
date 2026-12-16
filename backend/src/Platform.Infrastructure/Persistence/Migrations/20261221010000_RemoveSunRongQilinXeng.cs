using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sun Rồng (501), Kỳ Lân (508) and Xèng (404) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2A): their switches,
    /// the rows that point at them, and their lease rows; refused while one of them has a live round or a crowd pool. The SQL lives in
    /// Persistence/Sql/V730_remove_sunrong_qilin_xeng.sql.
    /// </summary>
    public partial class RemoveSunRongQilinXeng : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V730_remove_sunrong_qilin_xeng.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
