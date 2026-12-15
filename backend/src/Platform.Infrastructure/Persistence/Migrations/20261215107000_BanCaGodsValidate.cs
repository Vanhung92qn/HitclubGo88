using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V605's award CHECK validated and the golden god's items indexed, CONCURRENTLY (step P4b): outside a transaction — CONCURRENTLY runs
    /// in none —, a command a statement, each safe to run twice (LiveMigration repeats a migration that gave way whole; as V602). The SQL
    /// lives in Persistence/Sql/V606_banca_gods_validate.sql.
    /// </summary>
    public partial class BanCaGodsValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in EmbeddedSql.ReadStatements("V606_banca_gods_validate.sql"))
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
