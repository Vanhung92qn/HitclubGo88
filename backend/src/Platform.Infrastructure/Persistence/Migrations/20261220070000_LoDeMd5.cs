using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lô Đề Siêu Tốc MD5 (2303), the gen-B clients' Lô Đề Nhanh (docs/cong/go88/HOP-DONG-LO-DE.md §5–§8; chat #7's step 1): game.lode_draw
    /// takes 2303 — scheduled draws (status 0) for the tickets bought ahead, a sheet and its md5 commitment from the opening —, the catalog
    /// its 13 rows, and its lease row and switch closed, on every database; the CHECKs replaced NOT VALID (V681 validates them). The SQL
    /// lives in Persistence/Sql/V680_lode_md5.sql.
    /// </summary>
    public partial class LoDeMd5 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V680_lode_md5.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
