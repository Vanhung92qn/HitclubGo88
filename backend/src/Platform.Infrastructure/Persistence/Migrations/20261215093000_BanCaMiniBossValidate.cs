using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V601's CHECKs validated, each piece of a boss made unique and the lucky fish's kills indexed, CONCURRENTLY (step B3b): outside a
    /// transaction — CONCURRENTLY runs in none —, a command a statement, each safe to run twice (LiveMigration repeats a migration that
    /// gave way whole; as V507). The SQL lives in Persistence/Sql/V602_banca_mini_boss_validate.sql.
    /// </summary>
    public partial class BanCaMiniBossValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in EmbeddedSql.ReadStatements("V602_banca_mini_boss_validate.sql"))
            {
                migrationBuilder.Sql(statement, suppressTransaction: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
