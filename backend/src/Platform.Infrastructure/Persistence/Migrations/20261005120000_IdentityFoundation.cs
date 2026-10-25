using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>Identity schema: players, logins and their tokens. The SQL lives in Persistence/Sql/V003_identity.sql.</summary>
    public partial class IdentityFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V003_identity.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Players own ledger accounts: dropping them would orphan money history. Forward-only, like the ledger.
            throw new NotSupportedException("Identity migrations are forward-only.");
        }
    }
}
