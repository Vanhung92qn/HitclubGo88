using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hắc Hồng 610 (a new family, the Hitclub and Go88 vgmn_88; ticket 23 of batch 4, the lead 2026-12-27): its rounds — committed at the
    /// open (the three cards drawn, a key, their SHA-256) —, their shown cards and where those came from, positions, bets and pending set
    /// results, escrow kind 82, its lease row, its switch closed and its jackpot pool, on every database. The SQL lives in
    /// Persistence/Sql/V920_hachong.sql.
    /// </summary>
    public partial class HacHong : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V920_hachong.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
