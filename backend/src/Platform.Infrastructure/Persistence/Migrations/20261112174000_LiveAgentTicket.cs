using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C3b: the C5 live pages' agent tickets — <c>game.live_agent_ticket</c> (their SHA-256, the login they were asked
    /// under, at most 12 hours). The SQL lives in Persistence/Sql/V359_live_agent_ticket.sql.
    /// </summary>
    public partial class LiveAgentTicket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V359_live_agent_ticket.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
