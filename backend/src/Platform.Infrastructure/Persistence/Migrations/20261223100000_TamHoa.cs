using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tam Hoa 602 (a new family, the Hitclub and Go88 vgmn_89; step TH2 of the lane's plan, the lead 2026-12-17): its rounds — committed at
    /// the open (the drawn result, a key, its SHA-256), their shown result, its source and the jackpot's reels written at the close —,
    /// positions, bets and pending set results, escrow kind 78, its lease row, its switch closed and its jackpot pool, on every database. The
    /// SQL lives in Persistence/Sql/V790_tamhoa.sql.
    /// </summary>
    public partial class TamHoa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V790_tamhoa.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
