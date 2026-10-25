using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7c: a Tài Xỉu round's crowd chunks (game.crowd_chunk) are counted and deleted with it by the ledger compaction
    /// (ledger.compact_rounds). The SQL lives in Persistence/Sql/V020_crowd_compaction.sql.
    /// </summary>
    public partial class CrowdCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V020_crowd_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Migrations are forward-only.");
        }
    }
}
