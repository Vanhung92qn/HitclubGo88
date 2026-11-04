using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes Blackjack's rounds (docs/THIET-KE-BLACKJACK.md section 8): the ledger compaction and the statistics, kind 14 and escrow 27. The
    /// SQL lives in Persistence/Sql/V161_blackjack_compaction.sql.
    /// </summary>
    public partial class BlackjackCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V161_blackjack_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Compaction migrations are forward-only.");
        }
    }
}
