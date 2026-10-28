using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin pages' six SECURITY DEFINER functions get NOLOGIN owners of their own — admin_board_reader for the four
    /// reads, jackpot_asker for the two jackpot asks — each with exactly what its functions read and write, instead of the
    /// superuser that ran their migrations (CLAUDE.md §3.3); grants and owners only, no lock a running round holds. The SQL
    /// lives in Persistence/Sql/V140_admin_definer_owners.sql.
    /// </summary>
    public partial class AdminDefinerOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V140_admin_definer_owners.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
