using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>Ledger and outbox schemas. The SQL lives in Persistence/Sql/V002_ledger_foundation.sql.</summary>
    public partial class LedgerFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V002_ledger_foundation.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling a ledger back means deleting money history. Forward-only, by design.
            throw new NotSupportedException("Ledger migrations are forward-only.");
        }
    }
}
