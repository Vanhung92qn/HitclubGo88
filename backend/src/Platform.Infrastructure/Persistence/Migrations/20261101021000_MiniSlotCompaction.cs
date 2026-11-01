using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes the mini slots' spins (docs/THIET-KE-MINI-SLOT.md section 9): reference kind 15, no escrow, each game's newest
    /// kept. The SQL lives in Persistence/Sql/V171_minislot_compaction.sql.
    /// </summary>
    public partial class MiniSlotCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V171_minislot_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: spins hold money's history.");
        }
    }
}
