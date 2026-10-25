using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu (gid 100) admin live-table read (P8 level 2): a read-only SECURITY DEFINER function
    /// game.taixiu_admin_table(gid) the admin host may EXECUTE to show the current round, bettors and history on the chỉnh
    /// cầu page — its only window onto the round/bet tables. The SQL lives in Persistence/Sql/V038_taixiu_admin_table.sql.
    /// </summary>
    public partial class TaiXiuAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V038_taixiu_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
