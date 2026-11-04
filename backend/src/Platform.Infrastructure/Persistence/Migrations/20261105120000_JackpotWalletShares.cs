using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The shared jackpot, version 2: a real player's share of a pop is marked (game.jackpot_share.wallet) and paid through the
    /// ledger; Rồng Hổ's ask and pop guard no longer refuse a wallet on the gate. The SQL lives in
    /// Persistence/Sql/V270_jackpot_wallet_shares.sql (docs/THIET-KE-HU.md §6, §8).
    /// </summary>
    public partial class JackpotWalletShares : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V270_jackpot_wallet_shares.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
