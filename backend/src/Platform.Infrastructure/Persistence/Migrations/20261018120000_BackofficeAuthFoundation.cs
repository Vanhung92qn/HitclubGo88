using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The P8 admin panel's authentication foundation: a login role of its own (backoffice_app), the backoffice schema
    /// (admin users, roles, permissions, sessions) and an append-only audit schema. The SQL lives in
    /// Persistence/Sql/V030_backoffice_auth_foundation.sql.
    /// </summary>
    public partial class BackofficeAuthFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V030_backoffice_auth_foundation.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
