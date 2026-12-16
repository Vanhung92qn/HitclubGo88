using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator Classic (2506) gets its own numbers and its jackpot (docs/cong/go88/HOP-DONG-AVIATOR.md §4, §8): game.aviator_version (what
    /// the guards, the admin's crash lever and the reconciliation read of each version's rules), the family's three rate CHECKs widened to
    /// x2,000 (added back NOT VALID; V671 validates them), the round's and the bet's guards and the crash lever by the version, and
    /// Classic's pool, its jackpot off. The SQL lives in Persistence/Sql/V670_aviator_classic_jackpot.sql.
    /// </summary>
    public partial class AviatorClassicJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V670_aviator_classic_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
