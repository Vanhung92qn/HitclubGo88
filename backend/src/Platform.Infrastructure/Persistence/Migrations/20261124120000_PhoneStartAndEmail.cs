using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bot's own link for one phone request (its start code, kept as a hash, and the Telegram user that opened it last) and the
    /// email a player typed in the game (docs/THIET-KE-XAC-MINH-SDT.md §2.8, §2.9). The SQL lives in
    /// Persistence/Sql/V492_phone_start_and_email.sql.
    /// </summary>
    public partial class PhoneStartAndEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V492_phone_start_and_email.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
