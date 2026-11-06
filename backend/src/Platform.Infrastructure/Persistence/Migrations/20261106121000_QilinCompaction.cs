using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Qilin: the five shared compaction and statistics functions rebuilt from V231 with a Qilin branch, reference kind 26
    /// allowed in a batch. The SQL lives in Persistence/Sql/V291_qilin_compaction.sql.
    /// </summary>
    public partial class QilinCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V291_qilin_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
