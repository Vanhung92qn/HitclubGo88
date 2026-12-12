using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B5 of the operations upgrade: an index of the compaction's batches by kind and last id, for the read a transaction that creates
    /// a slot spin, an X2 gamble or a cc30 session makes once it wrote the row — a request P7b compacted, asked again, is refused. The
    /// SQL lives in Persistence/Sql/V558_compaction_batch_reach.sql.
    /// </summary>
    public partial class CompactionBatchReach : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V558_compaction_batch_reach.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
