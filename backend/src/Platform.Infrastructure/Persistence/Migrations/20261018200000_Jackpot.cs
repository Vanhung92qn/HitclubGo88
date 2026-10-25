using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The jackpot core (docs/THIET-KE-HU.md model A, LAB ONLY): one pool a game, an operator's asks that a round pop it, who a
    /// pop was shared to — no ledger. On main since 2026-10-22 (the owner's order). The SQL lives in
    /// Persistence/Sql/V031_jackpot.sql.
    /// </summary>
    public partial class Jackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V031_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
