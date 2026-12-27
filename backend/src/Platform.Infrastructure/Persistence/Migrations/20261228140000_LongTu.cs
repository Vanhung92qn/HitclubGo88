using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Long Tu 612 (a new family, the Hitclub and Go88 vgmn_203; ticket 25 of đợt 4, the lead 2026-12-27): its rounds — committed at the
    /// open (the eight cards dealt then, the six quotes counted from them, a key, its SHA-256), their shown cards, result and source
    /// written at the close —, positions, bets and pending set results, escrow kind 84, its lease row and its switch closed, on every
    /// database. The SQL lives in Persistence/Sql/V940_longtu.sql.
    /// </summary>
    public partial class LongTu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V940_longtu.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
