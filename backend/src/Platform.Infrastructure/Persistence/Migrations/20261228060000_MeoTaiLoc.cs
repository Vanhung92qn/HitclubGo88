using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mèo Tài Lộc (605), the cluster-pays slot the gen-B clients call 224 (docs/cong/go88/HOP-DONG-SLOT-LON.md section 6): the CHECK that
    /// counts a spin's symbols widened for a tumble's grids (NOT VALID, no scan under the lock), its five jackpots, and its switch closed,
    /// on every database. The SQL lives in Persistence/Sql/V860_meotailoc.sql.
    /// </summary>
    public partial class MeoTaiLoc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V860_meotailoc.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
