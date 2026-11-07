using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Bắn Cá's rooms 3 and 4: ledger.compact_rounds, rebuilt on V341's, takes a session's awards and pops with it.
    /// The SQL lives in Persistence/Sql/V344_banca_bosses_compaction.sql.
    /// </summary>
    public partial class BanCaBossesCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V344_banca_bosses_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
