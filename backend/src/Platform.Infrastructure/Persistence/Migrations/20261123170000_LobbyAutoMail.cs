using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The automatic mails (News &amp; Mail lane, Phase 3): a welcome, a jackpot share paid, a big win — their settings and markers. The SQL
    /// lives in Persistence/Sql/V487_auto_mail.sql.
    /// </summary>
    public partial class LobbyAutoMail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V487_auto_mail.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
