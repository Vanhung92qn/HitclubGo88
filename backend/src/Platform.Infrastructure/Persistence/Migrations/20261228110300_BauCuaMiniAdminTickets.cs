using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bau Cua Mini 4012's lucky numbers for the admin board: one read-only function the page's reader asks for the rounds the
    /// board named. The SQL lives in Persistence/Sql/V913_baucua_mini_admin_tickets.sql.
    /// </summary>
    public partial class BauCuaMiniAdminTickets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V913_baucua_mini_admin_tickets.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
