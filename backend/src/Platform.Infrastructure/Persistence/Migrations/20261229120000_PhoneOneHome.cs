using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// One home for a player's number: identity.phone_link, whichever way it was activated (ticket 03, package 4, 2026-12-27). The
    /// SQL lives in Persistence/Sql/V824_phone_one_home.sql.
    /// </summary>
    public partial class PhoneOneHome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V824_phone_one_home.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
