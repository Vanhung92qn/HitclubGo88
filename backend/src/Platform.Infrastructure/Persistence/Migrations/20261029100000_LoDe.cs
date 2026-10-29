using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lô Đề (gid 302) and Lô Đề Nhanh (gid 303): draws, tickets and the catalog, the escrow kind of a draw, the lease
    /// rows and the switches, inserted closed — new tables and rows, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V130_lode.sql (docs/THIET-KE-LO-DE.md §6).
    /// </summary>
    public partial class LoDe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V130_lode.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
