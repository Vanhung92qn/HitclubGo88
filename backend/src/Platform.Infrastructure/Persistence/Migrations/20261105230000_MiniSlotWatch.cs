using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mini slots' admin page made to watch the players (docs/THIET-KE-MINI-SLOT.md section 8): each game's tile, who is
    /// spinning now, and a span of business days with what the house kept. The SQL lives in Persistence/Sql/V174_minislot_watch.sql.
    /// </summary>
    public partial class MiniSlotWatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V174_minislot_watch.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
