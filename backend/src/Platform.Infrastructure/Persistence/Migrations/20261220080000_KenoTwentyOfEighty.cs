using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Keno 2415 (version TwentyOfEighty of the Keno family, the gen-B portals' Keno; step K2): its own rounds, positions, bets and pending
    /// set results, escrow kind 76, its lease row and its switch closed, on every database. The SQL lives in
    /// Persistence/Sql/V690_keno_twenty_of_eighty.sql.
    /// </summary>
    public partial class KenoTwentyOfEighty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V690_keno_twenty_of_eighty.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
