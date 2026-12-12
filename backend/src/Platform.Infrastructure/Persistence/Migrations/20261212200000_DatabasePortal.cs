using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 1.1 of the Hitclub and Go88 portals: the database's portal, written once by the migrator, checked by every process at startup
    /// (PortalStamp, PortalGuard). The SQL lives in Persistence/Sql/V570_database_portal.sql.
    /// </summary>
    public partial class DatabasePortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V570_database_portal.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
