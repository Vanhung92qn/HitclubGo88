using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A Xì Dách table remembers its newest round (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2): the driver's look at the tables reads it by its
    /// primary key instead of walking the rounds. The SQL lives in Persistence/Sql/V501_xidach_table_latest_round.sql.
    /// </summary>
    public partial class XiDachTableLatestRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V501_xidach_table_latest_round.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
