using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mail of a player's finished deposit or withdrawal request (News &amp; Mail lane, Phase 3): the per-request marker and the
    /// instant mails start from. The SQL lives in Persistence/Sql/V484_money_result_mail.sql.
    /// </summary>
    public partial class LobbyMoneyResultMail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V484_money_result_mail.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
