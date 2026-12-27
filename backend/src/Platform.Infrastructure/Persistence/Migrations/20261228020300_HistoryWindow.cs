using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The player's own bet-history window (ticket 06 item 5): lobby.history_setting — the retention they picked and when they last pressed
    /// "XOÁ" —, its assert trigger and the runtime's grants. The SQL lives in Persistence/Sql/V843_history_window.sql.
    /// </summary>
    public partial class HistoryWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V843_history_window.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
