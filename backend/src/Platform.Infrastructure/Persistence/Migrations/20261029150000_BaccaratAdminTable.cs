using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Baccarat's admin board: one read-only SECURITY DEFINER function owned by admin_board_reader — the newest round (its cards
    /// only once closed), its gates and real bettors, the last settled rounds for the roads, the pending set result. The SQL
    /// lives in Persistence/Sql/V152_baccarat_admin_table.sql (docs/THIET-KE-BACCARAT.md §4.11).
    /// </summary>
    public partial class BaccaratAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V152_baccarat_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
