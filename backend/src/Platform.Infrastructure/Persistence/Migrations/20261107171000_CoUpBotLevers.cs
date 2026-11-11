using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Co Up's bots under the levers (gid 402; docs/THIET-KE-CO-UP.md section 11.1, step D2): skill 4 and the give percent. The SQL lives in Persistence/Sql/V334_coup_bot_levers.sql.
    /// </summary>
    public partial class CoUpBotLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V334_coup_bot_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
