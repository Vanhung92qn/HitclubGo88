using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo (gid 407): the MD5 commitment goes NON-BINDING (owner 2026-12-08, docs/HOP-DONG-SICBO.md section 8, LAB). The MD5 is now
    /// md5(key_r || '|' || result_key) of two random strings that do not encode the dice, so steering the result leaves the published
    /// MD5 opening. A new key_r column, backfilled to the dice string a legacy round committed to; the commitment and key CHECKs
    /// swapped; the transition trigger keeping key_r too. No money. The SQL lives in Persistence/Sql/V554_sicbo_non_binding_commit.sql.
    /// </summary>
    public partial class SicboNonBindingCommit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V554_sicbo_non_binding_commit.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
