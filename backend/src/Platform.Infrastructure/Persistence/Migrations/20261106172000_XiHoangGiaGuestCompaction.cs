using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Xi Hoang Gia's guests: ledger.compact_rounds, rebuilt on V281, counts and deletes a round's shown guest bets with it. The SQL lives in
    /// Persistence/Sql/V265_xihoanggia_guest_compaction.sql.
    /// </summary>
    public partial class XiHoangGiaGuestCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V265_xihoanggia_guest_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
