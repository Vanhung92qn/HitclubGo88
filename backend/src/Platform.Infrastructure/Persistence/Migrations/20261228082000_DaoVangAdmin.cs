using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Đào Vàng 607's admin lever and its board (docs/cong/go88/HOP-DONG-DAO-VANG.md §11): the order waiting for a player's next
    /// session (game.daovang_force), what the session carries of it (rig_gold, rig_id, source), the session guard replaced so
    /// that only a rigged session may deal its unbroken rocks again, and the two SECURITY DEFINER windows the chỉnh cầu page
    /// reads. The SQL lives in Persistence/Sql/V882_daovang_admin.sql.
    /// </summary>
    public partial class DaoVangAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V882_daovang_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Schema migrations are forward-only: a lever is never unmade, it is turned off.");
        }
    }
}
