using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lô Đề Siêu Tốc MD5's admin page (2303): its board and one draw of it, two reads of admin_board_reader. The SQL lives in
    /// Persistence/Sql/V850_lode_md5_admin.sql.
    /// </summary>
    public partial class LoDeMd5Admin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V850_lode_md5_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
