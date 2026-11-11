using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xi Hoang Gia's admin page, version 2 (P8, read-only): the board replaced with each table's seats, limits and the round that ended
    /// last, plus the business day and one round as the page opens it - definer functions of admin_board_reader, column grants to it, no
    /// lock a running round holds. The SQL lives in Persistence/Sql/V266_xihoanggia_admin_v2.sql.
    /// </summary>
    public partial class XiHoangGiaAdminVersion2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V266_xihoanggia_admin_v2.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
