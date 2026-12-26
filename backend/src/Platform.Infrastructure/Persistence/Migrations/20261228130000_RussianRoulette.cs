using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Russian Roulette 611 (a new family, the Hitclub and Go88 vgmn_98; the lead approved the contract, 2026-12-27): its rounds —
    /// committed at the open (the drawn outcome, a key, its SHA-256), their shown outcome, its source, the jackpot's reels and the show's
    /// end written at the close —, positions, bets and pending set results, escrow kind 83, its lease row, its switch closed and its
    /// jackpot pool, on every database. The SQL lives in Persistence/Sql/V930_russianroulette.sql.
    /// </summary>
    public partial class RussianRoulette : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V930_russianroulette.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
