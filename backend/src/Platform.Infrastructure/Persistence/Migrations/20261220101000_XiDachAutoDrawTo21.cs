using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Dách AutoDrawTo21 under the canonical id 2422 (docs/cong/THIET-KE-XI-DACH-DOI-B.md step X2): its switch (closed), its lease row
    /// and its public tables; the index the store reads to refuse a bet resent from another round; V720's deploy window closed (its
    /// DEFAULT and its key on the player alone); backoffice_app reads a table's game. The SQL lives in
    /// Persistence/Sql/V721_xidach_auto_draw_to_21.sql.
    /// </summary>
    public partial class XiDachAutoDrawTo21 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V721_xidach_auto_draw_to_21.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
