using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for the cc30 slot family: the five shared compaction and statistics functions rebuilt from V291 with a cc30 slot branch,
    /// reference kind 25 allowed in a batch; the statistics' roles read a session's money, never its state. The SQL lives in
    /// Persistence/Sql/V281_cc30slot_compaction.sql.
    /// </summary>
    public partial class Cc30SlotCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V281_cc30slot_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
