using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phone verification over the players' Telegram bot (docs/THIET-KE-XAC-MINH-SDT.md §7): the link of an account to its number, the
    /// requests and codes, the misses, the events and the updates the bot handled. The SQL lives in
    /// Persistence/Sql/V490_phone_verification.sql.
    /// </summary>
    public partial class PhoneVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V490_phone_verification.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
