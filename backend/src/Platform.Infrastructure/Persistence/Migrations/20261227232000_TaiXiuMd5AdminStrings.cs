using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5's admin page: a round's md5, and the key of its string once it has closed — a view over closed rounds alone — and
    /// what its virtual table shows; read-only definer functions of admin_board_reader. The SQL lives in Persistence/Sql/V971_taixiu_md5_admin_strings.sql.
    /// </summary>
    public partial class TaiXiuMd5AdminStrings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V971_taixiu_md5_admin_strings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
